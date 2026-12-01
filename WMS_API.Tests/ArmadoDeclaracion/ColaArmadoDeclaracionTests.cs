using System;
using System.Linq;
using System.Threading.Tasks;
using WMS_API.Features.SegundoPlano;
using Xunit;

namespace WMS_API.Tests.ArmadoDeclaracion
{
    // Cola en memoria de cajas de Declaracion de Envio pendientes de armar. Sin SQL.
    public class ColaArmadoDeclaracionTests
    {
        private const string Caja = "IM0012345678";

        // ---- Deduplicacion ----

        [Fact]
        public void debe_encolar_caja_nueva_y_dejarla_pendiente()
        {
            var cola = Ayuda.Cola();

            Assert.True(cola.Encolar(Caja));

            Assert.Equal(1, cola.Pendientes);
            Assert.Equal(new[] { Caja }, Ayuda.Vaciar(cola.Lector(cola.ParticionDe(Caja))));
        }

        [Fact]
        public void debe_deduplicar_misma_caja_sin_distinguir_mayusculas()
        {
            var cola = Ayuda.Cola();

            cola.Encolar("IM0012345678");
            cola.Encolar("im0012345678");
            cola.Encolar("Im0012345678");

            Assert.Equal(1, cola.Pendientes);
            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public void debe_devolver_true_al_encolar_caja_que_ya_estaba_en_cola()
        {
            // Decision del implementador: la caja queda pendiente de armar igual.
            var cola = Ayuda.Cola();
            cola.Encolar(Caja);

            Assert.True(cola.Encolar(Caja.ToLowerInvariant()));
        }

        [Fact]
        public void debe_encolar_por_separado_cajas_distintas()
        {
            var cola = Ayuda.Cola();

            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");
            cola.Encolar("IM0000000003");

            Assert.Equal(3, cola.Pendientes);
            Assert.Equal(3, Ayuda.VaciarTodo(cola).Count);
        }

        [Fact]
        public void debe_encolar_una_sola_vez_la_misma_caja_escaneada_en_paralelo()
        {
            // Tres escaneres (y el barrido) sobre la misma caja al mismo tiempo.
            var cola = Ayuda.Cola();

            Parallel.For(0, 2000, i => cola.Encolar(i % 2 == 0 ? Caja : Caja.ToLowerInvariant()));

            Assert.Equal(1, cola.Pendientes);
            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        // ---- Re-encolar despues de iniciar el armado ----

        [Fact]
        public void debe_permitir_reencolar_la_caja_tras_marcar_iniciada()
        {
            var cola = Ayuda.Cola();
            cola.Encolar(Caja);
            var lector = cola.Lector(cola.ParticionDe(Caja));
            Assert.True(lector.TryRead(out var leida));

            cola.MarcarIniciada(leida);

            Assert.Equal(0, cola.Pendientes);
            Assert.True(cola.Encolar(Caja));
            Assert.Equal(1, cola.Pendientes);
            Assert.Equal(new[] { Caja }, Ayuda.Vaciar(lector));
        }

        [Fact]
        public void debe_reencolar_tras_marcar_iniciada_aunque_el_reescaneo_venga_en_otras_mayusculas()
        {
            var cola = Ayuda.Cola();
            cola.Encolar(Caja);
            cola.Lector(cola.ParticionDe(Caja)).TryRead(out var leida);

            cola.MarcarIniciada(leida);

            Assert.True(cola.Encolar(Caja.ToLowerInvariant()));
            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public void debe_ignorar_marcar_iniciada_con_caja_nula_o_que_no_esta_en_cola()
        {
            var cola = Ayuda.Cola();
            cola.Encolar(Caja);

            cola.MarcarIniciada(null);
            cola.MarcarIniciada("IM9999999999");

            Assert.Equal(1, cola.Pendientes);
        }

        // ---- Cola llena ----

        [Fact]
        public void debe_rechazar_caja_cuando_la_cola_esta_llena()
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1);
            Assert.True(cola.Encolar("IM0000000001"));

            Assert.False(cola.Encolar("IM0000000002"));
        }

        [Fact]
        public void no_debe_dejar_marcada_la_caja_rechazada_por_cola_llena()
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");

            // Solo cuenta la que entro.
            Assert.Equal(1, cola.Pendientes);

            // Al liberar espacio, la rechazada entra de nuevo (no la bloquea la deduplicacion).
            var lector = cola.Lector(0);
            lector.TryRead(out var primera);
            cola.MarcarIniciada(primera);
            Assert.True(cola.Encolar("IM0000000002"));
            Assert.Equal(new[] { "IM0000000002" }, Ayuda.Vaciar(lector));
        }

        [Fact]
        public void debe_registrar_aviso_de_cola_llena_con_la_caja()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1, logger: logger);
            cola.Encolar("IM0000000001");

            cola.Encolar("IM0000000002");

            var aviso = Assert.Single(logger.Avisos);
            Assert.Contains("cola llena", aviso);
            Assert.Contains("IM0000000002", aviso);
        }

        // ---- Particiones ----

        [Theory]
        [InlineData("IM0012345678", "im0012345678")]
        [InlineData("IM0000000001", "Im0000000001")]
        [InlineData("IM001234567", "iM001234567")]
        public void debe_asignar_la_misma_particion_a_la_misma_caja_sin_importar_mayusculas(string caja, string variante)
        {
            var cola = Ayuda.Cola(particiones: 2);

            Assert.Equal(cola.ParticionDe(caja), cola.ParticionDe(variante));
            Assert.Equal(cola.ParticionDe(caja), cola.ParticionDe(caja));
        }

        [Fact]
        public void debe_poner_la_caja_en_el_lector_de_su_particion()
        {
            var cola = Ayuda.Cola(particiones: 2);
            cola.Encolar(Caja);
            int propia = cola.ParticionDe(Caja);
            int otra = 1 - propia;

            Assert.Empty(Ayuda.Vaciar(cola.Lector(otra)));
            Assert.Equal(new[] { Caja }, Ayuda.Vaciar(cola.Lector(propia)));
        }

        [Fact]
        public void debe_reencolar_la_caja_en_la_misma_particion_tras_iniciar_el_armado()
        {
            // Re-escaneo durante el armado: va a la misma particion, asi nunca se arma dos veces a la vez.
            var cola = Ayuda.Cola(particiones: 2);
            cola.Encolar(Caja);
            int propia = cola.ParticionDe(Caja);
            cola.Lector(propia).TryRead(out var leida);
            cola.MarcarIniciada(leida);

            cola.Encolar(Caja.ToLowerInvariant());

            Assert.Empty(Ayuda.Vaciar(cola.Lector(1 - propia)));
            Assert.Single(Ayuda.Vaciar(cola.Lector(propia)));
        }

        [Fact]
        public void debe_repartir_cajas_distintas_entre_las_particiones_y_dentro_del_rango()
        {
            var cola = Ayuda.Cola(particiones: 2);
            var particiones = Enumerable.Range(1, 200)
                .Select(i => cola.ParticionDe($"IM{i:D10}"))
                .ToList();

            Assert.All(particiones, p => Assert.InRange(p, 0, 1));
            Assert.Contains(0, particiones);
            Assert.Contains(1, particiones);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void debe_usar_al_menos_una_particion_si_la_configuracion_es_invalida(int particiones)
        {
            var cola = Ayuda.Cola(particiones: particiones);

            Assert.Equal(1, cola.Particiones);
            Assert.True(cola.Encolar(Caja));
            Assert.Equal(0, cola.ParticionDe(Caja));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void debe_usar_capacidad_minima_de_uno_si_la_configuracion_es_invalida(int capacidad)
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: capacidad);

            Assert.True(cola.Encolar("IM0000000001"));
            Assert.False(cola.Encolar("IM0000000002"));
        }

        // ---- Completar (apagado) ----

        [Fact]
        public void debe_devolver_false_sin_error_al_encolar_despues_de_completar()
        {
            var cola = Ayuda.Cola();
            cola.Completar();

            var resultado = cola.Encolar(Caja);

            Assert.False(resultado);
            Assert.Equal(0, cola.Pendientes);
        }

        [Fact]
        public void debe_devolver_false_al_encolar_tras_completar_aunque_la_caja_ya_estuviera_en_cola()
        {
            var cola = Ayuda.Cola();
            cola.Encolar(Caja);
            cola.Completar();

            Assert.False(cola.Encolar(Caja));
        }

        [Fact]
        public async Task debe_dejar_leer_lo_encolado_antes_de_completar_y_luego_cerrar_el_lector()
        {
            var cola = Ayuda.Cola(particiones: 1);
            cola.Encolar("IM0000000001");
            cola.Encolar("IM0000000002");

            cola.Completar();

            var lector = cola.Lector(0);
            Assert.Equal(new[] { "IM0000000001", "IM0000000002" }, Ayuda.Vaciar(lector));
            await Ayuda.ConLimite(lector.Completion);
        }

        [Fact]
        public void debe_tolerar_completar_dos_veces()
        {
            var cola = Ayuda.Cola();
            cola.Completar();

            var error = Record.Exception(() => cola.Completar());

            Assert.Null(error);
        }

        // ---- Habilitado = false ----

        [Fact]
        public void no_debe_encolar_si_esta_deshabilitada()
        {
            var cola = Ayuda.Cola(habilitado: false);

            Assert.False(cola.Habilitado);
            Assert.False(cola.Encolar(Caja));
            Assert.Equal(0, cola.Pendientes);
            Assert.Empty(Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public void debe_estar_habilitada_y_con_dos_particiones_con_los_valores_por_defecto()
        {
            var cola = new ColaArmadoDeclaracion(Microsoft.Extensions.Options.Options.Create(new OpcionesArmadoDeclaracion()));

            Assert.True(cola.Habilitado);
            Assert.Equal(2, cola.Particiones);
        }

        // ---- Codigos vacios o mal escaneados ----

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void debe_rechazar_caja_vacia_o_en_blanco_sin_error(string caja)
        {
            var cola = Ayuda.Cola();

            var resultado = cola.Encolar(caja);

            Assert.False(resultado);
            Assert.Equal(0, cola.Pendientes);
        }

        [Fact]
        public void debe_encolar_codigo_pegado_como_cualquier_caja()
        {
            // El escaneo no rechaza pegados (fuera de alcance); la cola tampoco. El SP no los encuentra en AX.
            var cola = Ayuda.Cola();

            Assert.True(cola.Encolar("IM0012345678IM0012345679"));
            Assert.Equal(1, cola.Pendientes);
        }

        // ======== Ronda 2 ========

        // ---- IntentarEncolar: tres resultados ----

        [Fact]
        public void debe_devolver_Encolada_para_caja_nueva()
        {
            var cola = Ayuda.Cola();

            Assert.Equal(ResultadoEncolar.Encolada, cola.IntentarEncolar(Caja));
        }

        [Fact]
        public void debe_devolver_YaEnCola_para_caja_que_ya_estaba_sin_iniciar()
        {
            var cola = Ayuda.Cola();
            cola.IntentarEncolar(Caja);

            Assert.Equal(ResultadoEncolar.YaEnCola, cola.IntentarEncolar(Caja.ToLowerInvariant()));
            Assert.Single(Ayuda.VaciarTodo(cola));
        }

        [Fact]
        public void debe_devolver_Encolada_otra_vez_tras_marcar_iniciada()
        {
            var cola = Ayuda.Cola();
            cola.IntentarEncolar(Caja);
            cola.Lector(cola.ParticionDe(Caja)).TryRead(out var leida);
            cola.MarcarIniciada(leida);

            Assert.Equal(ResultadoEncolar.Encolada, cola.IntentarEncolar(Caja));
        }

        [Fact]
        public void debe_devolver_Rechazada_con_la_cola_llena()
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1);
            cola.IntentarEncolar("IM0000000001");

            Assert.Equal(ResultadoEncolar.Rechazada, cola.IntentarEncolar("IM0000000002"));
        }

        [Fact]
        public void debe_devolver_Rechazada_si_esta_deshabilitada()
        {
            var cola = Ayuda.Cola(habilitado: false);

            Assert.Equal(ResultadoEncolar.Rechazada, cola.IntentarEncolar(Caja));
        }

        [Fact]
        public void debe_devolver_Rechazada_despues_de_completar()
        {
            var cola = Ayuda.Cola();
            cola.Completar();

            Assert.Equal(ResultadoEncolar.Rechazada, cola.IntentarEncolar(Caja));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void debe_devolver_Rechazada_para_caja_vacia_o_en_blanco(string caja)
        {
            var cola = Ayuda.Cola();

            Assert.Equal(ResultadoEncolar.Rechazada, cola.IntentarEncolar(caja));
        }

        [Fact]
        public void debe_mantener_Encolar_true_para_Encolada_y_YaEnCola_y_false_para_Rechazada()
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1);

            Assert.True(cola.Encolar("IM0000000001"));   // Encolada
            Assert.True(cola.Encolar("IM0000000001"));   // YaEnCola
            Assert.False(cola.Encolar("IM0000000002"));  // Rechazada (llena)
        }

        // ---- Espacios finales (TrimEnd) ----

        [Theory]
        [InlineData("IM0012345678 ")]
        [InlineData("IM0012345678   ")]
        [InlineData("im0012345678 ")]
        public void debe_tratar_como_la_misma_caja_con_y_sin_espacios_finales(string conEspacios)
        {
            var cola = Ayuda.Cola();
            cola.IntentarEncolar(Caja);

            Assert.Equal(ResultadoEncolar.YaEnCola, cola.IntentarEncolar(conEspacios));
            Assert.Equal(1, cola.Pendientes);
        }

        [Theory]
        [InlineData("IM0012345678 ")]
        [InlineData("IM0012345678     ")]
        [InlineData("im0012345678  ")]
        public void debe_asignar_la_misma_particion_con_y_sin_espacios_finales(string conEspacios)
        {
            var cola = Ayuda.Cola(particiones: 2);

            Assert.Equal(cola.ParticionDe(Caja), cola.ParticionDe(conEspacios));
        }

        [Fact]
        public void debe_escribir_en_el_canal_la_caja_sin_espacios_finales()
        {
            var cola = Ayuda.Cola();

            cola.IntentarEncolar("IM0012345678   ");

            Assert.Equal(new[] { Caja }, Ayuda.Vaciar(cola.Lector(cola.ParticionDe(Caja))));
        }

        [Fact]
        public void debe_desmarcar_con_MarcarIniciada_aunque_la_caja_traiga_espacios_finales()
        {
            var cola = Ayuda.Cola();
            cola.IntentarEncolar(Caja);
            cola.Lector(cola.ParticionDe(Caja)).TryRead(out _);

            cola.MarcarIniciada(Caja + "  ");

            Assert.Equal(0, cola.Pendientes);
            Assert.Equal(ResultadoEncolar.Encolada, cola.IntentarEncolar(Caja));
        }

        [Fact]
        public void no_debe_quitar_espacios_iniciales()
        {
            // SQL tampoco ignora los espacios al inicio: ' IM1' <> 'IM1'.
            var cola = Ayuda.Cola();
            cola.IntentarEncolar(Caja);

            Assert.Equal(ResultadoEncolar.Encolada, cola.IntentarEncolar(" " + Caja));
        }

        // ---- Aviso de cola llena limitado a 1 por minuto ----

        private static ColaArmadoDeclaracion ColaLlena(LoggerCaptura<ColaArmadoDeclaracion> logger, Func<long> reloj)
        {
            var cola = Ayuda.Cola(particiones: 1, capacidad: 1, logger: logger);
            cola.RelojMs = reloj;
            cola.IntentarEncolar("IM0000000000"); // ocupa el unico lugar
            return cola;
        }

        [Fact]
        public void debe_avisar_enseguida_la_primera_caja_rechazada_por_cola_llena()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            var cola = ColaLlena(logger, () => 1_000_000);

            cola.IntentarEncolar("IM0000000001");

            var aviso = Assert.Single(logger.Avisos);
            Assert.Contains("1 cajas", aviso);
            Assert.Contains("IM0000000001", aviso);
        }

        [Fact]
        public void debe_avisar_una_sola_vez_por_minuto_aunque_se_rechacen_varias_cajas()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            long ahora = 1_000_000;
            var cola = ColaLlena(logger, () => ahora);

            cola.IntentarEncolar("IM0000000001");
            for (int i = 2; i <= 6; i++)
            {
                ahora += 10_000; // hasta 50 s despues del primer aviso
                cola.IntentarEncolar($"IM{i:D10}");
            }

            Assert.Single(logger.Avisos);
        }

        [Fact]
        public void debe_no_avisar_antes_de_cumplirse_el_minuto()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            long ahora = 1_000_000;
            var cola = ColaLlena(logger, () => ahora);
            cola.IntentarEncolar("IM0000000001");

            ahora += 59_999;
            cola.IntentarEncolar("IM0000000002");

            Assert.Single(logger.Avisos);
        }

        [Fact]
        public void debe_avisar_pasado_un_minuto_con_el_conteo_acumulado_de_rechazadas()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            long ahora = 1_000_000;
            var cola = ColaLlena(logger, () => ahora);
            cola.IntentarEncolar("IM0000000001");          // aviso 1 (1 rechazada)
            cola.IntentarEncolar("IM0000000002");          // silenciada
            cola.IntentarEncolar("IM0000000003");          // silenciada

            ahora += 60_000;
            cola.IntentarEncolar("IM0000000004");          // aviso 2 (3 desde el aviso anterior)

            var avisos = logger.Avisos.ToList();
            Assert.Equal(2, avisos.Count);
            Assert.Contains("3 cajas", avisos[1]);
            Assert.Contains("IM0000000004", avisos[1]);
        }

        [Fact]
        public void debe_avisar_una_sola_vez_con_rechazos_concurrentes_en_el_mismo_instante()
        {
            var logger = new LoggerCaptura<ColaArmadoDeclaracion>();
            var cola = ColaLlena(logger, () => 1_000_000);

            Parallel.For(1, 500, i => cola.IntentarEncolar($"IM{i:D10}"));

            Assert.Single(logger.Avisos);
        }

        // ---- Logger que lanza ----

        [Fact]
        public void no_debe_lanzar_error_al_rechazar_por_cola_llena_aunque_el_logger_falle()
        {
            // Contrato de IColaArmadoDeclaracion: "Nunca bloquea ni lanza error". El escaneo
            // (getBoxesReserved) llama Encolar despues de guardar la caja; si lanza, el operario ve error.
            var cola = new ColaArmadoDeclaracion(
                Microsoft.Extensions.Options.Options.Create(Ayuda.Opciones(particiones: 1, capacidad: 1)),
                new LoggerQueLanza<ColaArmadoDeclaracion>());
            cola.IntentarEncolar("IM0000000001");

            var error = Record.Exception(() => cola.IntentarEncolar("IM0000000002"));

            Assert.Null(error);
        }
    }
}
