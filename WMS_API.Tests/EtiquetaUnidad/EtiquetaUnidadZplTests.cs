using Core.DTOs.EtiquetaUnidad;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WMS_API.Features.Repositories;
using Xunit;

namespace WMS_API.Tests.EtiquetaUnidad
{
    // ZPL de la etiqueta de unidad: rollo de precios 1 x 1.5 pulg, 3 a lo ancho, texto girado.
    public class EtiquetaUnidadZplTests
    {
        private const string Impresora203 = "10.1.1.208";   // inicio 700, 203 dpi
        private const string Impresora86 = "10.1.1.86";     // inicio 615, 203 dpi
        private const string Impresora300 = "10.1.1.114";   // inicio 915, 300 dpi

        private static EtiquetaUnidadGeneradaDto Etiqueta(string formato = "A", long serial = 90000001) => new EtiquetaUnidadGeneradaDto
        {
            Id = (int)(serial - 90000000),
            Serial = serial,
            Formato = formato,
            CodigoQR = formato == "A" || formato == "B" || formato == "C"
                ? $"30 1 1 995 36 0016,L,GI,7424667593072,OP-00047621 001,PRV-000000454,1,{serial}" : null,
            Articulo = "30 1 1 995 36 0016",
            Descripcion = "POLO MODA HOMBRE REGULAR FIT",
            ColorId = "GI",
            ColorNombre = "GRIS JADE",
            Talla = "L",
            EAN = "7424667593072",
            Composicion = "ALGODON 50% / POLIESTER 50%",
            EstiloA = "KP995",
            EstiloB = "1 1 995 36 0016",
            EstiloC = "30 11 995 36 0016",
            EstiloD = "995360016",
            WorkOrderId = "OP-00047621 001",
            Lote = "BODEG",
            Sigla = "MA",
            UnidadesPaquete = 1,
            CodigoBase = "VI184",
            Marca = "PEPE",
            EstiloF = "03 184 0006",
            Referencia = "4862-26"
        };

        private static string Zpl(string impresora, params EtiquetaUnidadGeneradaDto[] etiquetas)
            => IM_WMS_EtiquetaUnidadRepository.ConstruirZpl(etiquetas.ToList(), impresora);

        // x (^FO) del primer campo cuyo texto es exactamente "texto"
        private static int XDe(string zpl, string texto)
        {
            var m = Regex.Match(zpl, @"\^FO(\d+),\d+[^F]*?(\^FB[^\^]*)?(\^FR)?\^FD" + Regex.Escape(texto) + @"\^FS");
            Assert.True(m.Success, $"No se encontro el texto '{texto}' en el ZPL");
            return int.Parse(m.Groups[1].Value);
        }

        private static int Contar(string zpl, string patron) => Regex.Matches(zpl, patron).Count;

        [Fact]
        public void Encabezado_203dpi_igual_a_etiquetas_de_precio_sin_ancho_ni_largo()
        {
            string zpl = Zpl(Impresora203, Etiqueta());
            Assert.StartsWith("^XA^CI28^MD5^PRC^FWN", zpl);
            Assert.DoesNotContain("^PW", zpl);
            Assert.DoesNotContain("^LL", zpl);
            Assert.EndsWith("^XZ", zpl);
        }

        [Fact]
        public void Encabezado_300dpi_igual_a_etiqueta_de_precio_normal()
        {
            string zpl = Zpl(Impresora300, Etiqueta());
            Assert.StartsWith("^XA^CI28^FWN^PW1200^PR2", zpl);
        }

        [Theory]
        [InlineData(Impresora203, 730)]   // 700 + 30, como imprimirEtiquetaXs
        [InlineData(Impresora86, 645)]    // 615 + 30
        [InlineData(Impresora300, 965)]   // 915 + 50, como imprimirEtiquetaNormal
        public void Primera_etiqueta_empieza_donde_empiezan_las_de_precio(string impresora, int arriba)
        {
            // Descripcion corta para que no se achique: va en d = 2 con alto 18 (escalados en 300 dpi)
            var e = Etiqueta();
            e.Descripcion = "POLO";
            string zpl = Zpl(impresora, e);
            double escala = impresora == Impresora300 ? 335.0 / 227.0 : 1.0;
            int esperado = arriba - (int)System.Math.Round(2 * escala) - (int)System.Math.Round(18 * escala);
            Assert.Equal(esperado, XDe(zpl, "POLO"));
        }

        [Theory]
        [InlineData(Impresora203, 227)]
        [InlineData(Impresora86, 227)]
        [InlineData(Impresora300, 335)]
        public void Etiquetas_de_la_fila_separadas_como_las_de_precio(string impresora, int separacion)
        {
            string zpl = Zpl(impresora, Etiqueta(serial: 1), Etiqueta(serial: 2), Etiqueta(serial: 3));
            var xs = Regex.Matches(zpl, @"\^FO(\d+),\d+\^A0R,\d+,\d+\^FB\d+,1,0,L\^FDPOLO MODA HOMBRE REGULAR FIT")
                          .Select(m => int.Parse(m.Groups[1].Value)).ToList();
            Assert.Equal(3, xs.Count);
            Assert.Equal(separacion, xs[0] - xs[1]);
            Assert.Equal(separacion, xs[1] - xs[2]);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(3, 1)]
        [InlineData(4, 2)]
        [InlineData(7, 3)]
        public void Tres_etiquetas_por_bloque_XA(int etiquetas, int bloques)
        {
            var lista = Enumerable.Range(1, etiquetas).Select(i => Etiqueta(serial: 90000000 + i)).ToArray();
            string zpl = Zpl(Impresora203, lista);
            Assert.Equal(bloques, Contar(zpl, @"\^XA"));
            Assert.Equal(bloques, Contar(zpl, @"\^XZ"));
        }

        [Theory]
        [InlineData("A", true)]
        [InlineData("B", true)]
        [InlineData("C", true)]
        [InlineData("D", false)]
        [InlineData("E", false)]
        [InlineData("F", false)]
        public void Solo_A_B_y_C_llevan_QR(string formato, bool conQr)
        {
            string zpl = Zpl(Impresora203, Etiqueta(formato));
            Assert.Equal(conQr, zpl.Contains("^BQN"));
        }

        [Fact]
        public void QR_lleva_el_codigo_completo_con_su_serial()
        {
            string zpl = Zpl(Impresora203, Etiqueta("A", 90000123));
            Assert.Contains("^FDMA,30 1 1 995 36 0016,L,GI,7424667593072,OP-00047621 001,PRV-000000454,1,90000123^FS", zpl);
        }

        [Fact]
        public void Cada_etiqueta_de_la_orden_lleva_su_propio_serial()
        {
            string zpl = Zpl(Impresora203, Etiqueta(serial: 90000001), Etiqueta(serial: 90000002), Etiqueta(serial: 90000003));
            Assert.Contains(",90000001^FS", zpl);
            Assert.Contains(",90000002^FS", zpl);
            Assert.Contains(",90000003^FS", zpl);
        }

        [Theory]
        [InlineData("A")]
        [InlineData("B")]
        [InlineData("C")]
        [InlineData("D")]
        [InlineData("E")]
        [InlineData("F")]
        public void Todos_los_formatos_llevan_EAN13_con_12_digitos(string formato)
        {
            string zpl = Zpl(Impresora203, Etiqueta(formato));
            Assert.Contains("^BER,", zpl);
            Assert.Contains("^FD742466759307^FS", zpl);   // el digito verificador lo calcula la impresora
        }

        [Fact]
        public void Formato_A_digitos_del_EAN_en_dos_grupos_entre_las_guardas()
        {
            string zpl = Zpl(Impresora203, Etiqueta("A"));
            Assert.Contains("^FD7 424667^FS", zpl);
            Assert.Contains("^FD593072^FS", zpl);
            Assert.DoesNotContain("^FD7424667593072^FS", zpl);   // ya no va corrido debajo de las barras
        }

        [Theory]
        [InlineData("C")]
        [InlineData("D")]
        [InlineData("E")]
        [InlineData("F")]
        public void Formatos_C_D_E_F_digitos_estandar_primer_digito_aparte(string formato)
        {
            string zpl = Zpl(Impresora203, Etiqueta(formato));
            Assert.Contains("^FD7^FS", zpl);
            Assert.Contains("^FD424667^FS", zpl);
            Assert.Contains("^FD593072^FS", zpl);
        }

        [Fact]
        public void Formato_A_lleva_estilo_talla_uds_y_sigla()
        {
            string zpl = Zpl(Impresora203, Etiqueta("A"));
            Assert.Contains("^FDKP995^FS", zpl);
            Assert.Contains("^FDL^FS", zpl);
            Assert.Contains("^FDUds^FS", zpl);
            Assert.Contains("^FDMA^FS", zpl);
            Assert.Contains("^FDColor: GI - GRIS JADE^FS", zpl);
        }

        [Fact]
        public void Formato_B_lleva_estilo_sin_prefijo_OP_lote_y_AX()
        {
            string zpl = Zpl(Impresora203, Etiqueta("B"));
            Assert.Contains("^FD1 1 995 36 0016^FS", zpl);
            Assert.Contains("^FDOP-00047621 001^FS", zpl);
            Assert.Contains("^FDBODEG^FS", zpl);
            Assert.Contains("^FDAX^FS", zpl);
            Assert.Contains("^FDPr^FS", zpl);
        }

        [Fact]
        public void Formato_F_sin_sombreado_ni_circulo()
        {
            string zpl = Zpl(Impresora203, Etiqueta("F"));
            Assert.DoesNotContain("^GB", zpl);      // sin franja negra
            Assert.DoesNotContain("^FR", zpl);      // sin texto invertido
            Assert.DoesNotContain("^GC", zpl);      // sin circulo alrededor de la talla
            Assert.Contains("^FDTalla^FS", zpl);
            Assert.Contains("^FDL^FS", zpl);        // la talla en texto normal
            Assert.Contains("^FDPEPE.^FS", zpl);
            Assert.Contains("^FDVI184^FS", zpl);
            Assert.Contains("^FD03 184 0006^FS", zpl);
            Assert.Contains("^FDOP-00049722   4862-26^FS".Replace("00049722", "00047621"), zpl);   // OP sin la linea
        }

        [Fact]
        public void Formato_F_marca_Mott_and_Bow()
        {
            var e = Etiqueta("F");
            e.Marca = "MOTT & BOW";
            string zpl = Zpl(Impresora203, e);
            Assert.Contains("^FDMOTT & BOW^FS", zpl);
            Assert.DoesNotContain("^FDPEPE.^FS", zpl);
        }

        [Fact]
        public void Quita_los_caracteres_de_control_ZPL_de_los_datos()
        {
            var e = Etiqueta("A");
            e.Descripcion = "POLO ^XZ~JR PRUEBA";
            string zpl = Zpl(Impresora203, e);
            Assert.Contains("^FDPOLO XZJR PRUEBA^FS", zpl);
            Assert.Equal(1, Contar(zpl, @"\^XZ"));   // solo el cierre real
        }

        [Fact]
        public void Texto_largo_se_achica_parejo_sin_aplastar_la_letra()
        {
            var e = Etiqueta("A");
            e.Descripcion = "BOXER HOMBRE BRIEF PRINT TEQUILA & TACOS 3PACK";
            string zpl = Zpl(Impresora203, e);
            var m = Regex.Match(zpl, @"\^A0R,(\d+),(\d+)\^FB\d+,1,0,L\^FDBOXER HOMBRE BRIEF PRINT TEQUILA & TACOS 3PACK\^FS");
            Assert.True(m.Success);
            int alto = int.Parse(m.Groups[1].Value), ancho = int.Parse(m.Groups[2].Value);
            Assert.True(alto < 18, "Debe achicarse el alto");
            Assert.True(ancho >= alto * 0.8 - 1, $"Ancho {ancho} muy angosto para alto {alto}");
            Assert.True(e.Descripcion.Length * ancho * 0.58 <= 240 + 1, "Debe caber en el area util");
        }

        [Fact]
        public void Todo_queda_dentro_del_area_util_de_la_etiqueta()
        {
            foreach (var formato in new[] { "A", "B", "C", "D", "E", "F" })
            {
                string zpl = Zpl(Impresora203, Etiqueta(formato));
                foreach (Match m in Regex.Matches(zpl, @"\^FO(\d+),(\d+)"))
                {
                    int x = int.Parse(m.Groups[1].Value), y = int.Parse(m.Groups[2].Value);
                    Assert.InRange(y, 18, 264);           // a lo largo: margen izquierdo y borde derecho
                    Assert.InRange(x, 730 - 205, 730);    // dentro de la primera etiqueta (1 pulg)
                }
            }
        }

        [Theory]
        [InlineData("A", "PR905AH")]
        [InlineData("B", "121 1514 543 0004")]
        [InlineData("C", "30 11 920 31 0001")]
        [InlineData("D", "801290025")]
        [InlineData("E", "STYLE X")]
        public void El_estilo_editado_reemplaza_el_del_formato(string formato, string estilo)
        {
            var e = Etiqueta(formato);
            IM_WMS_EtiquetaUnidadRepository.AplicarEstilo(e, estilo);
            string zpl = Zpl(Impresora203, e);
            Assert.Contains(estilo, zpl);
        }

        // Tobillera en paquete (foto 2026-11-19): AX 3-Pack-D, la etiqueta dice Talla:7-9 y "3 Pack"
        private static EtiquetaUnidadGeneradaDto Tobillera()
        {
            var e = Etiqueta("C");
            e.Articulo = "30 1 1 518 31 0001";
            e.Descripcion = "TOBILLERA MUJER CORTA";
            e.ColorId = "O1";
            e.ColorNombre = "BLANCO PLANTILLA GRIS/GRISHL/NEGRO";
            e.Talla = "3-Pack-D";
            e.TallaEtiqueta = "7-9";
            e.Pack = "3 Pack";
            e.EAN = "7423398638205";
            e.CodigoQR = "30 1 1 518 31 0001,3-Pack-D,O1,7423398638205,OP-00050000 001,INTERMODA,1,90000001";
            return e;
        }

        [Fact]
        public void Formato_C_calceta_en_paquete_imprime_rango_y_pack()
        {
            string zpl = Zpl(Impresora203, Tobillera());
            Assert.Contains("^FDTalla:7-9^FS", zpl);
            Assert.DoesNotContain("Talla:3-Pack-D", zpl);
            Assert.Contains("^FDTOBILLERA MUJER CORTA 3 Pack^FS", zpl);
            Assert.Contains(",3-Pack-D,", zpl);   // el QR sigue con la talla de AX
        }

        [Fact]
        public void Formato_C_no_repite_pack_si_la_descripcion_ya_lo_dice()
        {
            var e = Tobillera();
            e.Descripcion = "CALCETA HOMBRE ALTA 3PACK";
            Assert.Equal("CALCETA HOMBRE ALTA 3PACK", IM_WMS_EtiquetaUnidadRepository.DescripcionConPack(e));
        }

        [Fact]
        public void Sin_talla_de_etiqueta_se_imprime_la_de_AX()
        {
            var e = Etiqueta("D");
            Assert.Equal("L", IM_WMS_EtiquetaUnidadRepository.TallaImpresa(e));
            Assert.Contains("^FDTalla:L^FS", Zpl(Impresora203, e));
        }

        [Fact]
        public void Formato_C_color_largo_en_dos_lineas_sin_letra_apretada()
        {
            string zpl = Zpl(Impresora203, Tobillera());
            var m = Regex.Match(zpl, @"\^A0R,(\d+),(\d+)\^FB(\d+),(\d+),0,C\^FDColor:O1 ([^\^]*)\^FS");
            Assert.True(m.Success, "No se encontro el color");
            Assert.Equal("2", m.Groups[4].Value);                          // 2 lineas
            Assert.True(int.Parse(m.Groups[2].Value) >= 9, "letra muy angosta");
            Assert.Equal("BLANCO PLANTILLA GRIS/GRISHL/NEGRO", m.Groups[5].Value);  // completo

            var largo = Tobillera();
            largo.ColorNombre = "LIGHT GREY HTR-PINK/LIGHT GREY HRT-GREY/LIGHT GREY HTR-PURPL";
            var m2 = Regex.Match(Zpl(Impresora203, largo), @"\^A0R,(\d+),(\d+)\^FB\d+,2,0,C\^FD(Color:[^\^]*)\^FS");
            Assert.True(m2.Success);
            Assert.True(int.Parse(m2.Groups[2].Value) >= 9, "letra muy angosta");
            Assert.True(m2.Groups[3].Value.Length <= 53, "color sin cortar");
        }

        [Fact]
        public void Formato_F_el_codigo_base_no_se_modifica()
        {
            var e = Etiqueta("F");
            string original = e.CodigoBase;
            IM_WMS_EtiquetaUnidadRepository.AplicarEstilo(e, "VI999");
            Assert.Equal(original, e.CodigoBase);
            string zpl = Zpl(Impresora203, e);
            Assert.DoesNotContain("VI999", zpl);
            Assert.Contains($"^FD{original}^FS", zpl);
        }
    }
}
