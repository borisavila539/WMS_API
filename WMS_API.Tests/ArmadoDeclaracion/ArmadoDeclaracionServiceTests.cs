using Core.DTOs.DeclaracionEnvio;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WMS_API.Features.SegundoPlano;
using Xunit;

namespace WMS_API.Tests.ArmadoDeclaracion
{
    // Servicio de armado en segundo plano con un repositorio falso: consumidor, barrido y apagado. Sin SQL.
    public class ArmadoDeclaracionServiceTests
    {
        private readonly RepositorioArmadoFalso _repo = new RepositorioArmadoFalso();
        private readonly LoggerCaptura<ArmadoDeclaracionService> _logger = new LoggerCaptura<ArmadoDeclaracionService>();

        private ArmadoDeclaracionService Servicio(IColaArmadoDeclaracion cola, OpcionesArmadoDeclaracion opciones = null, ILogger<ArmadoDeclaracionService> logger = null) =>
            new ArmadoDeclaracionService(cola, _repo, Options.Create(opciones ?? new OpcionesArmadoDeclaracion()), logger ?? _logger);

        // SqlException no tiene constructor publico: se crea sin inicializar y se le pone el mensaje
        // en el campo privado de Exception (solo para probar MensajeDe; no ejecuta nada de SQL).
        private static System.Data.SqlClient.SqlException SqlExceptionCon(string mensaje)
        {
            var sql = (System.Data.SqlClient.SqlException)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(System.Data.SqlClient.SqlException));
            typeof(Exception).GetField("_message", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(sql, mensaje);
            return sql;
        }

        private static List<CajaPendienteArmado> Lista(params string[] cajas) =>
            cajas.Select(c => new CajaPendienteArmado { Boxnum = c }).ToList();

        // ---- Consumidor ----

        [Fact]
        public async Task debe_armar_en_orden_todas_las_cajas_de_la_particion()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");
            cola.Completar();

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(new[] { "IM0000000001", "IM0000000002", "IM0000000003" }, _repo.CajasArmadas);
            Assert.Equal(0, cola.Pendientes);
        }

        [Fact]
        public async Task debe_seguir_con_la_siguiente_caja_si_ArmarCaja_falla()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");
            cola.Completar();
            _repo.AlArmar = caja => caja == "IM0000000001"
                ? Task.FromException(new Exception("Timeout expired"))
                : Task.CompletedTask;

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(new[] { "IM0000000001", "IM0000000002", "IM0000000003" }, _repo.CajasArmadas);
        }

        [Fact]
        public async Task debe_seguir_con_la_siguiente_caja_si_ArmarCaja_lanza_de_forma_sincronica()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Completar();
            _repo.AlArmar = caja => caja == "IM0000000001"
                ? throw new InvalidOperationException("conexion cerrada")
                : Task.CompletedTask;

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(new[] { "IM0000000001", "IM0000000002" }, _repo.CajasArmadas);
        }

        [Fact]
        public async Task debe_seguir_consumiendo_aunque_fallen_todas_las_cajas()
        {
            // AX o el linked server caido: ninguna se arma, pero el consumidor no muere.
            var cola = Ayuda.Cola(particiones: 1);
            for (int i = 1; i <= 5; i++)
                cola.Encolar($"IM{i:D10}");
            cola.Completar();
            _repo.AlArmar = _ => Task.FromException(new Exception("linked server caido"));

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(5, _repo.CajasArmadas.Count);
            Assert.Equal(5, _logger.Avisos.Count());
        }

        [Fact]
        public async Task debe_registrar_aviso_con_la_caja_y_el_mensaje_interno_si_el_armado_falla()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Completar();
            _repo.AlArmar = _ => Task.FromException(new Exception("envoltorio", new Exception("Lock request time out period exceeded")));

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            var aviso = Assert.Single(_logger.Avisos);
            Assert.Contains("IM0000000001", aviso);
            Assert.Contains("Lock request time out period exceeded", aviso);
            Assert.DoesNotContain("envoltorio", aviso);
        }

        [Fact]
        public async Task debe_desmarcar_la_caja_antes_de_armarla()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Completar();
            int pendientesDuranteArmado = -1;
            _repo.AlArmar = _ =>
            {
                pendientesDuranteArmado = cola.Pendientes;
                return Task.CompletedTask;
            };

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(0, pendientesDuranteArmado);
        }

        [Fact]
        public async Task debe_volver_a_armar_la_caja_si_se_reescanea_durante_su_armado()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            bool reescaneada = false;
            _repo.AlArmar = caja =>
            {
                if (!reescaneada)
                {
                    reescaneada = true;
                    Assert.True(cola.Encolar("im0000000001"));
                    cola.Completar();
                }
                return Task.CompletedTask;
            };

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(2, _repo.CajasArmadas.Count);
        }

        [Fact]
        public async Task debe_terminar_el_consumidor_cuando_la_cola_se_completa_vacia()
        {
            var cola = Ayuda.Cola(particiones: 2);
            cola.Completar();
            var servicio = Servicio(cola);

            await Ayuda.ConLimite(Task.WhenAll(servicio.ConsumirAsync(0), servicio.ConsumirAsync(1)));

            Assert.Empty(_repo.CajasArmadas);
        }

        // ---- Barrido ----

        [Fact]
        public async Task debe_encolar_lo_que_devuelve_GetCajasPendientes()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002", "IM0000000003");

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(3, encoladas);
            Assert.Equal(3, cola.Pendientes);
            Assert.Equal(new[] { "IM0000000001", "IM0000000002", "IM0000000003" }, Ayuda.VaciarTodo(cola).OrderBy(c => c));
        }

        [Fact]
        public async Task debe_pasar_ventana_y_maximo_configurados_al_repositorio()
        {
            var cola = Ayuda.Cola();
            var opciones = new OpcionesArmadoDeclaracion { VentanaMinutos = 45, MaximoPorBarrido = 17 };

            await Servicio(cola, opciones).BarrerAsync();

            Assert.Equal(45, _repo.VentanaRecibida);
            Assert.Equal(17, _repo.MaximoRecibido);
        }

        [Fact]
        public async Task debe_usar_ventana_120_y_maximo_200_por_defecto_en_el_barrido()
        {
            await Servicio(Ayuda.Cola()).BarrerAsync();

            Assert.Equal(120, _repo.VentanaRecibida);
            Assert.Equal(200, _repo.MaximoRecibido);
        }

        [Fact]
        public async Task no_debe_duplicar_en_el_barrido_una_caja_que_ya_esta_en_cola()
        {
            var cola = Ayuda.Cola();
            cola.Encolar("IM0000000001");
            _repo.Pendientes = Lista("im0000000001", "IM0000000002");

            await Servicio(cola).BarrerAsync();

            Assert.Equal(2, cola.Pendientes);
            var enCola = Ayuda.VaciarTodo(cola);
            Assert.Equal(2, enCola.Count);
            Assert.Single(enCola, c => string.Equals(c, "IM0000000001", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task no_debe_duplicar_cajas_repetidas_en_el_mismo_barrido()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista("IM0000000001", "IM0000000001", "im0000000001");

            await Servicio(cola).BarrerAsync();

            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public async Task debe_contar_en_el_barrido_solo_las_cajas_nuevas()
        {
            // Ronda 2: las que ya estaban en cola (YaEnCola) no cuentan como armados perdidos.
            var cola = Ayuda.Cola();
            cola.Encolar("IM0000000001");
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002");

            int nuevas = await Servicio(cola).BarrerAsync();

            Assert.Equal(1, nuevas);
        }

        [Fact]
        public async Task debe_omitir_en_el_barrido_codigos_vacios_o_nulos_sin_error()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista(null, "", "  ", "IM0000000001");

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(1, encoladas);
            Assert.Equal(new[] { "IM0000000001" }, Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public async Task debe_encolar_en_el_barrido_solo_lo_que_cabe_si_la_cola_se_llena()
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 2);
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002", "IM0000000003", "IM0000000004");

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(2, encoladas);
            Assert.Equal(2, cola.Pendientes);
        }

        [Fact]
        public async Task debe_registrar_aviso_si_el_barrido_encola_cajas()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002");

            await Servicio(cola).BarrerAsync();

            var aviso = Assert.Single(_logger.Avisos);
            Assert.Contains("barrido", aviso);
            Assert.Contains("2", aviso);
        }

        [Fact]
        public async Task no_debe_registrar_aviso_si_el_barrido_no_encuentra_cajas()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista();

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, encoladas);
            Assert.Empty(_logger.Avisos);
            Assert.Contains(_logger.Entradas, e => e.Nivel == LogLevel.Information);
        }

        [Fact]
        public async Task no_debe_lanzar_error_si_GetCajasPendientes_falla()
        {
            var cola = Ayuda.Cola();
            _repo.ErrorPendientes = new Exception("envoltorio", new Exception("Could not find stored procedure 'SP_GetBoxesReservedPendientes'"));

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, encoladas);
            var aviso = Assert.Single(_logger.Avisos);
            Assert.Contains("SP_GetBoxesReservedPendientes", aviso);
        }

        [Fact]
        public async Task no_debe_lanzar_error_si_GetCajasPendientes_devuelve_null()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = null;

            var error = await Record.ExceptionAsync(() => Servicio(cola).BarrerAsync());

            Assert.Null(error);
        }

        [Fact]
        public async Task no_debe_encolar_en_el_barrido_si_la_cola_esta_completada()
        {
            var cola = Ayuda.Cola();
            cola.Completar();
            _repo.Pendientes = Lista("IM0000000001");

            int encoladas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, encoladas);
        }

        // ---- Ciclo de vida (StartAsync / StopAsync sin host) ----

        [Fact]
        public async Task debe_armar_lo_encolado_y_detenerse_rapido_al_apagar()
        {
            var cola = Ayuda.Cola();
            var servicio = Servicio(cola);
            await servicio.StartAsync(CancellationToken.None);

            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");
            await Ayuda.EsperarHasta(() => _repo.CajasArmadas.Count == 3);

            await Ayuda.ConLimite(servicio.StopAsync(CancellationToken.None));

            Assert.Equal(0, cola.Pendientes);
            Assert.False(cola.Encolar("IM0000000004"));
            Assert.Null(_repo.VentanaRecibida); // el primer barrido (30 s) no llego a correr
            Assert.Empty(_logger.Avisos);
        }

        [Fact]
        public async Task debe_avisar_cuantas_cajas_quedan_sin_armar_si_el_apagado_se_corta()
        {
            var cola = Ayuda.Cola(particiones: 1);
            var armadoColgado = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _repo.AlArmar = _ => armadoColgado.Task;
            var servicio = Servicio(cola);
            await servicio.StartAsync(CancellationToken.None);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");
            await Ayuda.EsperarHasta(() => _repo.CajasArmadas.Count == 1);

            using (var corte = new CancellationTokenSource(200))
                await Ayuda.ConLimite(servicio.StopAsync(corte.Token));

            try
            {
                var aviso = Assert.Single(_logger.Avisos);
                Assert.Contains("2 cajas sin armar", aviso);
            }
            finally
            {
                armadoColgado.TrySetResult(true);
            }
        }

        [Fact]
        public async Task no_debe_consumir_ni_barrer_si_esta_deshabilitado()
        {
            var cola = Ayuda.Cola(habilitado: false);
            _repo.Pendientes = Lista("IM0000000001");
            var servicio = Servicio(cola);

            await servicio.StartAsync(CancellationToken.None);
            await Ayuda.ConLimite(servicio.StopAsync(CancellationToken.None));

            Assert.Empty(_repo.CajasArmadas);
            Assert.Null(_repo.VentanaRecibida);
            Assert.Contains(_logger.Entradas, e => e.Nivel == LogLevel.Information && e.Mensaje.Contains("deshabilitado"));
        }

        // ======== Ronda 2 ========

        // ---- Espacios finales hasta el repositorio ----

        [Fact]
        public async Task debe_mandar_al_repositorio_la_caja_sin_espacios_finales()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001   ");
            cola.Completar();

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            Assert.Equal(new[] { "IM0000000001" }, _repo.CajasArmadas);
        }

        [Fact]
        public async Task debe_armar_una_sola_vez_la_caja_escaneada_con_y_sin_espacios_finales()
        {
            var cola = Ayuda.Cola(particiones: 2);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000001 ");
            cola.Completar();
            var servicio = Servicio(cola);

            await Ayuda.ConLimite(Task.WhenAll(servicio.ConsumirAsync(0), servicio.ConsumirAsync(1)));

            Assert.Equal(new[] { "IM0000000001" }, _repo.CajasArmadas);
        }

        [Fact]
        public async Task no_debe_duplicar_en_el_barrido_la_caja_que_viene_con_espacios_finales()
        {
            var cola = Ayuda.Cola();
            cola.Encolar("IM0000000001");
            _repo.Pendientes = Lista("IM0000000001  ");

            int nuevas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, nuevas);
            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        // ---- Warning del barrido solo si hay nuevas ----

        [Fact]
        public async Task debe_registrar_information_y_no_warning_si_todas_las_pendientes_ya_estaban_en_cola()
        {
            var cola = Ayuda.Cola();
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002");

            int nuevas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, nuevas);
            Assert.Empty(_logger.Avisos);
            var info = Assert.Single(_logger.Entradas, e => e.Nivel == LogLevel.Information);
            Assert.Contains("2 ya en cola", info.Mensaje);
        }

        [Fact]
        public async Task debe_registrar_warning_con_nuevas_pendientes_y_ya_en_cola()
        {
            var cola = Ayuda.Cola();
            cola.Encolar("IM0000000001");
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002", "IM0000000003");

            await Servicio(cola).BarrerAsync();

            var aviso = Assert.Single(_logger.Avisos);
            Assert.Contains("encolo 2 cajas", aviso);
            Assert.Contains("3 pendientes", aviso);
            Assert.Contains("1 ya en cola", aviso);
        }

        [Fact]
        public async Task no_debe_registrar_warning_si_el_barrido_solo_encuentra_rechazadas_por_cola_llena()
        {
            // Las rechazadas no son "nuevas": el aviso de cola llena lo da la cola, no el barrido.
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1);
            cola.Encolar("IM0000000000");
            _repo.Pendientes = Lista("IM0000000001", "IM0000000002");

            int nuevas = await Servicio(cola).BarrerAsync();

            Assert.Equal(0, nuevas);
            Assert.Empty(_logger.Avisos);
        }

        [Fact]
        public async Task debe_tolerar_elementos_nulos_en_la_lista_del_barrido()
        {
            var cola = Ayuda.Cola();
            _repo.Pendientes = new List<CajaPendienteArmado> { null, new CajaPendienteArmado { Boxnum = "IM0000000001" } };

            int nuevas = await Servicio(cola).BarrerAsync();

            Assert.Equal(1, nuevas);
        }

        // ---- Logger que lanza ----

        [Fact]
        public async Task debe_seguir_consumiendo_aunque_el_logger_lance_al_registrar_un_armado_fallido()
        {
            var logger = new LoggerQueLanza<ArmadoDeclaracionService>();
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");
            cola.Completar();
            _repo.AlArmar = caja => caja == "IM0000000002" ? Task.CompletedTask : Task.FromException(new Exception("AX caido"));

            var error = await Record.ExceptionAsync(() => Ayuda.ConLimite(Servicio(cola, logger: logger).ConsumirAsync(0)));

            Assert.Null(error);
            Assert.Equal(new[] { "IM0000000001", "IM0000000002", "IM0000000003" }, _repo.CajasArmadas);
            Assert.True(logger.Intentos >= 2);
        }

        [Fact]
        public async Task no_debe_lanzar_el_barrido_aunque_el_logger_lance()
        {
            var logger = new LoggerQueLanza<ArmadoDeclaracionService>();
            var cola = Ayuda.Cola();
            _repo.Pendientes = Lista("IM0000000001");

            var error = await Record.ExceptionAsync(() => Servicio(cola, logger: logger).BarrerAsync());

            Assert.Null(error);
            Assert.Equal(1, cola.Pendientes); // la caja quedo en cola aunque el log fallo
        }

        [Fact]
        public async Task no_debe_lanzar_el_barrido_si_fallan_el_repositorio_y_el_logger()
        {
            var logger = new LoggerQueLanza<ArmadoDeclaracionService>();
            _repo.ErrorPendientes = new Exception("timeout");

            var error = await Record.ExceptionAsync(() => Servicio(Ayuda.Cola(), logger: logger).BarrerAsync());

            Assert.Null(error);
        }

        // ---- MensajeDe ----

        [Fact]
        public void debe_devolver_el_mensaje_interno_si_no_hay_SqlException()
        {
            var ex = new Exception("envoltorio", new InvalidOperationException("conexion cerrada"));

            Assert.Equal("conexion cerrada", ArmadoDeclaracionService.MensajeDe(ex));
        }

        [Fact]
        public void debe_devolver_el_mensaje_propio_si_no_hay_interna()
        {
            Assert.Equal("timeout", ArmadoDeclaracionService.MensajeDe(new TimeoutException("timeout")));
        }

        [Fact]
        public void debe_preferir_el_mensaje_de_SqlException_aunque_venga_envuelta_en_varios_niveles()
        {
            var sql = SqlExceptionCon("Execution Timeout Expired");
            var ex = new Exception("ExecuteProcedure", new AggregateException("intermedia", sql));

            Assert.Equal("Execution Timeout Expired", ArmadoDeclaracionService.MensajeDe(ex));
        }

        [Fact]
        public void debe_devolver_el_mensaje_de_SqlException_si_es_la_excepcion_misma()
        {
            Assert.Equal("Could not find stored procedure", ArmadoDeclaracionService.MensajeDe(SqlExceptionCon("Could not find stored procedure")));
        }

        [Fact]
        public async Task debe_registrar_en_el_aviso_de_armado_el_mensaje_de_la_SqlException()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Completar();
            _repo.AlArmar = _ => Task.FromException(new Exception("envoltorio", new Exception("intermedia", SqlExceptionCon("Lock request time out period exceeded"))));

            await Ayuda.ConLimite(Servicio(cola).ConsumirAsync(0));

            var aviso = Assert.Single(_logger.Avisos);
            Assert.Contains("Lock request time out period exceeded", aviso);
            Assert.DoesNotContain("intermedia", aviso);
        }
    }
}
