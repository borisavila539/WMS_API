using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Channels;

namespace WMS_API.Features.SegundoPlano
{
    public enum ResultadoEncolar
    {
        // Entro a la cola en esta llamada.
        Encolada,
        // Ya estaba en cola sin iniciar: el armado pendiente toma este escaneo.
        YaEnCola,
        // No entro (deshabilitada, vacia, cola llena o completada); la recoge el barrido.
        Rechazada
    }

    // Cola en memoria de cajas de Declaracion de Envio pendientes de armar (SP_RefreshBoxReserved).
    // La escribe el escaneo (WMSRepository.getBoxesReserved) y el barrido; la consume ArmadoDeclaracionService.
    public interface IColaArmadoDeclaracion
    {
        // false = el escaneo arma en linea (sin @armar) y no se encola nada.
        bool Habilitado { get; }

        int Particiones { get; }

        // Cajas en cola sin iniciar (no cuenta la que se esta armando).
        int Pendientes { get; }

        // Nunca bloquea ni lanza error. true = la caja queda en cola (Encolada o YaEnCola);
        // false = Rechazada. Ver IntentarEncolar.
        bool Encolar(string caja);

        // Igual que Encolar, pero distingue si la caja entro ahora o ya estaba (lo usa el barrido).
        // Carrera conocida con la cola llena: un re-escaneo puede ver YaEnCola justo antes de que
        // la llamada que la estaba encolando la rechace y desmarque; la recoge el barrido.
        ResultadoEncolar IntentarEncolar(string caja);

        ChannelReader<string> Lector(int particion);

        // El consumidor la llama al sacar la caja, antes de armarla, para que un re-escaneo
        // durante el armado vuelva a encolarla.
        void MarcarIniciada(string caja);

        // Apagado: no se aceptan mas cajas; los consumidores vacian lo que quede.
        void Completar();
    }

    // Singleton sin dependencias de SQL (se prueba con xUnit).
    // - N particiones Channel acotadas, 1 lector cada una; una caja cae siempre en la misma particion,
    //   asi nunca se arma dos veces a la vez.
    // - Clave = caja sin espacios finales y sin distinguir mayusculas (igual que compara SQL).
    // - Siempre TryWrite: el escaneo nunca espera.
    public class ColaArmadoDeclaracion : IColaArmadoDeclaracion
    {
        private const long IntervaloAvisoColaLlenaMs = 60_000;

        private readonly Channel<string>[] _canales;
        private readonly ConcurrentDictionary<string, byte> _enCola =
            new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private readonly ILogger<ColaArmadoDeclaracion> _logger;
        private volatile bool _completada;

        // Aviso de cola llena limitado a uno por minuto, con las rechazadas acumuladas.
        private long _rechazadasSinAvisar;
        private long _ultimoAvisoMs;
        private int _huboAviso;

        public ColaArmadoDeclaracion(IOptions<OpcionesArmadoDeclaracion> opciones, ILogger<ColaArmadoDeclaracion> logger = null)
        {
            var valores = opciones.Value;
            _logger = logger ?? NullLogger<ColaArmadoDeclaracion>.Instance;
            Habilitado = valores.Habilitado;

            int particiones = Math.Max(1, valores.Particiones);
            int capacidad = Math.Max(1, valores.CapacidadPorParticion);

            _canales = new Channel<string>[particiones];
            for (int i = 0; i < particiones; i++)
            {
                _canales[i] = Channel.CreateBounded<string>(new BoundedChannelOptions(capacidad)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait
                });
            }
        }

        // Reloj en milisegundos; reemplazable en pruebas para verificar el limite de avisos.
        internal Func<long> RelojMs { get; set; } = () => Environment.TickCount64;

        public bool Habilitado { get; }

        public int Particiones => _canales.Length;

        public int Pendientes => _enCola.Count;

        public bool Encolar(string caja) => IntentarEncolar(caja) != ResultadoEncolar.Rechazada;

        public ResultadoEncolar IntentarEncolar(string caja)
        {
            if (!Habilitado || _completada || string.IsNullOrWhiteSpace(caja))
                return ResultadoEncolar.Rechazada;

            caja = Normalizar(caja);

            // Ya esta en cola: el armado lee IMBoxesReserved al ejecutarse, asi que toma este escaneo.
            if (!_enCola.TryAdd(caja, 0))
                return ResultadoEncolar.YaEnCola;

            if (_canales[ParticionDe(caja)].Writer.TryWrite(caja))
                return ResultadoEncolar.Encolada;

            // No entro: se desmarca para que el barrido pueda volver a encolarla.
            _enCola.TryRemove(caja, out _);
            try
            {
                if (_completada)
                    _logger.LogWarning("ArmadoDeclaracion: cola cerrada (apagado), la caja {Caja} no se encolo; la recoge el barrido", caja);
                else
                    AvisarColaLlena(caja);
            }
            catch
            {
                // Encolar corre dentro del escaneo: un proveedor de log roto no debe convertir
                // un rechazo (ya cubierto por el barrido) en un error 500 con la caja ya guardada.
            }
            return ResultadoEncolar.Rechazada;
        }

        public ChannelReader<string> Lector(int particion) => _canales[particion].Reader;

        public void MarcarIniciada(string caja)
        {
            if (caja != null)
                _enCola.TryRemove(Normalizar(caja), out _);
        }

        public void Completar()
        {
            _completada = true;
            foreach (var canal in _canales)
                canal.Writer.TryComplete();
        }

        // Estable dentro del proceso, sin distinguir mayusculas ni espacios finales.
        internal int ParticionDe(string caja)
        {
            int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(Normalizar(caja ?? string.Empty)) & int.MaxValue;
            return hash % _canales.Length;
        }

        // SQL compara ignorando solo los espacios finales ('IM1 ' = 'IM1'); tabs u otros blancos no.
        private static string Normalizar(string caja) => caja.TrimEnd(' ');

        private void AvisarColaLlena(string caja)
        {
            Interlocked.Increment(ref _rechazadasSinAvisar);

            long ahora = RelojMs();
            long ultimo = Interlocked.Read(ref _ultimoAvisoMs);
            bool primerAviso = Volatile.Read(ref _huboAviso) == 0;
            if (!primerAviso && ahora - ultimo < IntervaloAvisoColaLlenaMs)
                return;

            // Solo un hilo gana el turno de avisar.
            if (Interlocked.CompareExchange(ref _ultimoAvisoMs, ahora, ultimo) != ultimo)
                return;
            Volatile.Write(ref _huboAviso, 1);

            long rechazadas = Interlocked.Exchange(ref _rechazadasSinAvisar, 0);
            _logger.LogWarning(
                "ArmadoDeclaracion: cola llena, {Rechazadas} cajas no se encolaron desde el ultimo aviso (ultima: {Caja}); las recoge el barrido",
                rechazadas, caja);
        }
    }
}
