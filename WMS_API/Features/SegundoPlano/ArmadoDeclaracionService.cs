using Core.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Threading;
using System.Threading.Tasks;

namespace WMS_API.Features.SegundoPlano
{
    // Arma en segundo plano las cajas escaneadas en Declaracion de Envio:
    // - un consumidor por particion de la cola -> SP_RefreshBoxReserved (AX -> IMAllBoxesReserved);
    // - un barrido (30 s despues de arrancar y cada BarridoMinutos) que re-encola las cajas
    //   de la ventana que quedaron sin armar (cola llena, timeout, AX caido, reciclaje de IIS).
    // Ningun error termina un consumidor ni el barrido: en net5 una falla de ExecuteAsync es silenciosa
    // y una particion muerta dejaria sus cajas marcadas en la cola para siempre.
    public class ArmadoDeclaracionService : BackgroundService
    {
        private static readonly TimeSpan EsperaPrimerBarrido = TimeSpan.FromSeconds(30);

        private readonly IColaArmadoDeclaracion _cola;
        private readonly IArmadoDeclaracionRepository _repositorio;
        private readonly OpcionesArmadoDeclaracion _opciones;
        private readonly ILogger<ArmadoDeclaracionService> _logger;

        public ArmadoDeclaracionService(
            IColaArmadoDeclaracion cola,
            IArmadoDeclaracionRepository repositorio,
            IOptions<OpcionesArmadoDeclaracion> opciones,
            ILogger<ArmadoDeclaracionService> logger)
        {
            _cola = cola;
            _repositorio = repositorio;
            _opciones = opciones.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // No bloquear el arranque del host.
            await Task.Yield();

            if (!_cola.Habilitado)
            {
                RegistrarSinFallar(LogLevel.Information, "ArmadoDeclaracion: deshabilitado; el escaneo arma en linea");
                return;
            }

            var tareas = new List<Task>();
            for (int particion = 0; particion < _cola.Particiones; particion++)
                tareas.Add(ConsumirAsync(particion));
            tareas.Add(BarrerPeriodicamenteAsync(stoppingToken));

            await Task.WhenAll(tareas);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _cola.Completar();
            await base.StopAsync(cancellationToken);

            int pendientes = _cola.Pendientes;
            if (pendientes > 0)
                RegistrarSinFallar(LogLevel.Warning, "ArmadoDeclaracion: {Pendientes} cajas sin armar (en cola sin iniciar) al detener; las recoge el barrido al iniciar", pendientes);
        }

        // Sin token a proposito: durante el apagado sigue vaciando la cola hasta que el host corte.
        internal async Task ConsumirAsync(int particion)
        {
            await foreach (var caja in _cola.Lector(particion).ReadAllAsync())
            {
                try
                {
                    // Primero se desmarca: si algo falla despues, la caja ya puede volver a encolarse
                    // (re-escaneo o barrido).
                    _cola.MarcarIniciada(caja);
                    await ArmarAsync(caja);
                }
                catch (Exception ex)
                {
                    RegistrarError(ex, "ArmadoDeclaracion: error inesperado en la particion {Particion} con la caja {Caja}", particion, caja);
                }
            }
        }

        private async Task ArmarAsync(string caja)
        {
            try
            {
                await _repositorio.ArmarCaja(caja);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("ArmadoDeclaracion: no se pudo armar la caja {Caja}: {Mensaje}", caja, MensajeDe(ex));
            }
        }

        private async Task BarrerPeriodicamenteAsync(CancellationToken stoppingToken)
        {
            if (_opciones.BarridoMinutos <= 0)
                return;

            try
            {
                await Task.Delay(EsperaPrimerBarrido, stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await BarrerAsync();
                    }
                    catch (Exception ex)
                    {
                        RegistrarError(ex, "ArmadoDeclaracion: error inesperado en el barrido");
                    }
                    await Task.Delay(TimeSpan.FromMinutes(_opciones.BarridoMinutos), stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Apagado.
            }
        }

        // Devuelve cuantas cajas NUEVAS quedaron en cola (no cuenta las que ya estaban). Nunca lanza error.
        internal async Task<int> BarrerAsync()
        {
            try
            {
                var pendientes = await _repositorio.GetCajasPendientes(_opciones.VentanaMinutos, _opciones.MaximoPorBarrido);
                int total = pendientes?.Count ?? 0;

                int nuevas = 0;
                int yaEnCola = 0;
                if (pendientes != null)
                {
                    foreach (var pendiente in pendientes)
                    {
                        var resultado = _cola.IntentarEncolar(pendiente?.Boxnum);
                        if (resultado == ResultadoEncolar.Encolada)
                            nuevas++;
                        else if (resultado == ResultadoEncolar.YaEnCola)
                            yaEnCola++;
                    }
                }

                // Solo las nuevas indican armados perdidos o fallidos.
                if (nuevas > 0)
                    _logger.LogWarning("ArmadoDeclaracion: barrido encolo {Nuevas} cajas sin armar ({Pendientes} pendientes, {YaEnCola} ya en cola)", nuevas, total, yaEnCola);
                else
                    _logger.LogInformation("ArmadoDeclaracion: barrido sin cajas nuevas ({Pendientes} pendientes, {YaEnCola} ya en cola)", total, yaEnCola);

                return nuevas;
            }
            catch (Exception ex)
            {
                try
                {
                    _logger.LogWarning("ArmadoDeclaracion: fallo el barrido: {Mensaje}", MensajeDe(ex));
                }
                catch
                {
                    // Si falla el log no hay a donde avisar; el siguiente barrido reintenta.
                }
                return 0;
            }
        }

        // Prefiere el mensaje de SqlException (timeout, red, error del SP) aunque venga envuelta
        // por ExecuteProcedure. Nunca incluye la cadena de conexion.
        internal static string MensajeDe(Exception ex)
        {
            for (var actual = ex; actual != null; actual = actual.InnerException)
            {
                if (actual is SqlException sql)
                    return sql.Message;
            }
            return ex.InnerException?.Message ?? ex.Message;
        }

        // Para los logs fuera de los lazos (arranque deshabilitado, apagado): un proveedor de log roto
        // no debe hacer fallar el arranque ni el apagado del host.
        private void RegistrarSinFallar(LogLevel nivel, string mensaje, params object[] argumentos)
        {
            try
            {
                _logger.Log(nivel, mensaje, argumentos);
            }
            catch
            {
                // Sin a donde avisar.
            }
        }

        private void RegistrarError(Exception ex, string mensaje, params object[] argumentos)
        {
            try
            {
                _logger.LogError(ex, mensaje, argumentos);
            }
            catch
            {
                // Un proveedor de log roto no debe terminar el consumidor ni el barrido.
            }
        }
    }
}
