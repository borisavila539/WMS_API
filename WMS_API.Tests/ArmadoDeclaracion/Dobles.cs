using Core.DTOs.DeclaracionEnvio;
using Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;
using WMS_API.Features.SegundoPlano;

namespace WMS_API.Tests.ArmadoDeclaracion
{
    // Dobles y ayudas compartidas por las pruebas de la cola y del servicio. Nada aqui toca la base.

    // Repositorio falso: registra las cajas armadas y permite inyectar el comportamiento de cada armado.
    internal class RepositorioArmadoFalso : IArmadoDeclaracionRepository
    {
        public ConcurrentQueue<string> CajasArmadas { get; } = new ConcurrentQueue<string>();
        public List<CajaPendienteArmado> Pendientes { get; set; } = new List<CajaPendienteArmado>();
        public int? VentanaRecibida { get; private set; }
        public int? MaximoRecibido { get; private set; }
        public Exception ErrorPendientes { get; set; }

        // Se ejecuta en cada ArmarCaja despues de registrar la caja. Puede lanzar o devolver una tarea que no termina.
        public Func<string, Task> AlArmar { get; set; } = _ => Task.CompletedTask;

        public Task ArmarCaja(string boxNum)
        {
            CajasArmadas.Enqueue(boxNum);
            return AlArmar(boxNum);
        }

        public Task<List<CajaPendienteArmado>> GetCajasPendientes(int ventanaMinutos, int maximo)
        {
            VentanaRecibida = ventanaMinutos;
            MaximoRecibido = maximo;
            if (ErrorPendientes != null)
                throw ErrorPendientes;
            return Task.FromResult(Pendientes);
        }
    }

    // Logger que guarda los mensajes para verificar avisos (Visor de eventos en prod).
    internal class LoggerCaptura<T> : ILogger<T>
    {
        public ConcurrentQueue<(LogLevel Nivel, string Mensaje)> Entradas { get; } = new ConcurrentQueue<(LogLevel, string)>();

        public IEnumerable<string> Avisos => Entradas.Where(e => e.Nivel == LogLevel.Warning).Select(e => e.Mensaje);

        public IDisposable BeginScope<TState>(TState state) => SinAlcance.Instancia;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            => Entradas.Enqueue((logLevel, formatter(state, exception)));

        private class SinAlcance : IDisposable
        {
            public static readonly SinAlcance Instancia = new SinAlcance();
            public void Dispose() { }
        }
    }

    // Logger cuyo proveedor falla (p. ej. EventLog sin permisos): lanza en todos los niveles.
    internal class LoggerQueLanza<T> : ILogger<T>
    {
        public int Intentos;

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            System.Threading.Interlocked.Increment(ref Intentos);
            throw new InvalidOperationException("proveedor de log roto");
        }
    }

    internal static class Ayuda
    {
        public static OpcionesArmadoDeclaracion Opciones(bool habilitado = true, int particiones = 2, int capacidad = 500) =>
            new OpcionesArmadoDeclaracion
            {
                Habilitado = habilitado,
                Particiones = particiones,
                CapacidadPorParticion = capacidad
            };

        public static ColaArmadoDeclaracion Cola(bool habilitado = true, int particiones = 2, int capacidad = 500, ILogger<ColaArmadoDeclaracion> logger = null) =>
            new ColaArmadoDeclaracion(Options.Create(Opciones(habilitado, particiones, capacidad)), logger);

        // Saca sin esperar todo lo que haya en el lector.
        public static List<string> Vaciar(ChannelReader<string> lector)
        {
            var leidas = new List<string>();
            while (lector.TryRead(out var caja))
                leidas.Add(caja);
            return leidas;
        }

        // Todo lo que haya en todas las particiones.
        public static List<string> VaciarTodo(IColaArmadoDeclaracion cola)
        {
            var leidas = new List<string>();
            for (int i = 0; i < cola.Particiones; i++)
                leidas.AddRange(Vaciar(cola.Lector(i)));
            return leidas;
        }

        // Evita que una prueba se cuelgue si el consumidor no termina.
        public static async Task ConLimite(Task tarea, int milisegundos = 5000)
        {
            var ganadora = await Task.WhenAny(tarea, Task.Delay(milisegundos));
            Xunit.Assert.True(ganadora == tarea, $"La tarea no termino en {milisegundos} ms");
            await tarea;
        }

        public static async Task EsperarHasta(Func<bool> condicion, int milisegundos = 5000)
        {
            var limite = DateTime.UtcNow.AddMilliseconds(milisegundos);
            while (!condicion())
            {
                if (DateTime.UtcNow > limite)
                    throw new TimeoutException($"La condicion no se cumplio en {milisegundos} ms");
                await Task.Delay(10);
            }
        }
    }
}
