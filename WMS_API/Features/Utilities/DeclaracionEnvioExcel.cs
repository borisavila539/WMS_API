using Core.DTOs.DeclaracionEnvio;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace WMS_API.Features.Utilities
{
    /// <summary>
    /// Genera el Excel "Declaración de Envío" con el mismo estilo de la Nota de Despacho de tela
    /// (colores Intermoda, recuadros de información, tabla con encabezado oscuro y filas alternas,
    /// totales y firmas). Contenido = tabla dinámica del Excel "Registro de pedidos en Rack"
    /// + dirección de la tienda. La hoja queda sin proteger para que el usuario pueda editarla.
    /// </summary>
    public static class DeclaracionEnvioExcel
    {
        // Colores Intermoda (mismos de NotaDeDespachoTela2)
        private static readonly Color Navy = ColorTranslator.FromHtml("#0D1B2A");
        private static readonly Color Orange = ColorTranslator.FromHtml("#E06D12");
        private static readonly Color BgLight = ColorTranslator.FromHtml("#F8FAFC");
        private static readonly Color Gris = ColorTranslator.FromHtml("#64748B");
        private static readonly Color Borde = ColorTranslator.FromHtml("#CBD5E1");

        // Columnas de la tabla
        private const int ColNum = 1, ColDep = 2, ColCiu = 3, ColCli = 4, ColDir = 5, ColPed = 6,
                          ColAlb = 7, ColFac = 8, ColLis = 9, ColCajas = 10, ColUnid = 11, ColRev = 12;
        private const int Columnas = 12;
        private static readonly string[] Encabezados =
        {
            "#", "Departamento", "Ciudad", "Cliente", "Dirección de la tienda", "Pedido venta",
            "Albarán", "Factura", "Lista empaque", "Cajas", "Unidades", "Rev."
        };
        private static readonly double[] Anchos = { 5, 15, 15, 30, 40, 15, 14, 11, 13, 8, 10, 6 };

        // Firmas: (título, columna inicial, columna final). Se dejan columnas libres
        // entre bloques (4 y 6-7) para que las líneas de firma queden separadas y repartidas.
        private static readonly (string Titulo, int C1, int C2)[] Firmas =
        {
            ("Seguridad", 2, 3),
            ("Transporte", 5, 5),
            ("Créditos", 8, 11),
        };

        public static byte[] Generar(List<IMDeclaracionEnvio> data, string pais, string ubicacion, string fecha)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage();
            var ws = package.Workbook.Worksheets.Add("Declaración de Envío");
            ws.Cells.Style.Font.Name = "Arial";
            ws.Cells.Style.Font.Size = 9;
            ws.View.ShowGridLines = false;
            for (int i = 0; i < Columnas; i++) ws.Column(i + 1).Width = Anchos[i];

            int totalCajas = data.Sum(x => x.Cajas);
            int totalUnidades = data.Sum(x => x.Unidades);
            int totalPedidos = data.Select(x => x.PedidoVenta).Distinct().Count();
            int totalClientes = data.Select(x => x.NombreCliente).Distinct().Count();
            string fechaTexto = DateTime.TryParse(fecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
                ? f.ToString("dd/MM/yyyy") : fecha;
            string id = $"{totalCajas}-{totalUnidades}-{fechaTexto.Replace('/', '-')}";

            // ===================== ENCABEZADO =====================
            // Logotipo en texto como la nota de despacho: INTERM(O naranja)DɅ
            var logo = ws.Cells[1, 1, 1, 5];
            logo.Merge = true;
            var rt = ws.Cells[1, 1].RichText;
            AgregarTexto(rt, "INTERM", Navy);
            AgregarTexto(rt, "O", Orange);
            AgregarTexto(rt, "DɅ", Navy);
            ws.Row(1).Height = 30;
            logo.Style.VerticalAlignment = ExcelVerticalAlignment.Bottom;

            var razon = ws.Cells[2, 1, 2, 5];
            razon.Merge = true;
            ws.Cells[2, 1].Value = "INTERMODA S.A. DE C.V.";
            razon.Style.Font.Size = 7.5f;
            razon.Style.Font.Bold = true;
            razon.Style.Font.Color.SetColor(Gris);

            var titulo = ws.Cells[1, 8, 1, Columnas];
            titulo.Merge = true;
            ws.Cells[1, 8].Value = "DECLARACIÓN DE ENVÍO";
            titulo.Style.Font.Size = 14;
            titulo.Style.Font.Bold = true;
            titulo.Style.Font.Color.SetColor(Navy);
            titulo.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            titulo.Style.VerticalAlignment = ExcelVerticalAlignment.Bottom;

            var numero = ws.Cells[2, 8, 2, Columnas];
            numero.Merge = true;
            ws.Cells[2, 8].Value = $"ID {id}";
            numero.Style.Font.Size = 11;
            numero.Style.Font.Bold = true;
            numero.Style.Font.Color.SetColor(Orange);
            numero.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;

            // Línea gruesa azul bajo el encabezado
            ws.Cells[2, 1, 2, Columnas].Style.Border.Bottom.Style = ExcelBorderStyle.Thick;
            ws.Cells[2, 1, 2, Columnas].Style.Border.Bottom.Color.SetColor(Navy);
            ws.Row(3).Height = 8;

            // ===================== RECUADROS DE INFORMACIÓN =====================
            Recuadro(ws, 4, 1, 5, Navy, "INFORMACIÓN DEL ENVÍO", new[]
            {
                ("País:", pais),
                ("Ubicación:", ubicacion),
                ("Fecha:", fechaTexto),
            });
            Recuadro(ws, 4, 7, Columnas, Orange, "RESUMEN", new[]
            {
                ("Cajas / Unidades:", $"{totalCajas:N0} cajas   ·   {totalUnidades:N0} unidades"),
                ("Clientes / Pedidos:", $"{totalClientes:N0} clientes   ·   {totalPedidos:N0} pedidos"),
                ("Generado:", DateTime.Now.ToString("dd/MM/yyyy hh:mm tt")),
            });
            ws.Row(8).Height = 8;

            // ===================== TABLA DE DETALLE =====================
            const int filaEnc = 9;
            for (int i = 0; i < Columnas; i++) ws.Cells[filaEnc, i + 1].Value = Encabezados[i];
            var enc = ws.Cells[filaEnc, 1, filaEnc, Columnas];
            enc.Style.Font.Bold = true;
            enc.Style.Font.Size = 8;
            enc.Style.Font.Color.SetColor(Color.White);
            enc.Style.Fill.PatternType = ExcelFillStyle.Solid;
            enc.Style.Fill.BackgroundColor.SetColor(Navy);
            enc.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            enc.Style.WrapText = true;
            ws.Cells[filaEnc, ColCajas, filaEnc, ColUnid].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            ws.Cells[filaEnc, ColNum].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            ws.Cells[filaEnc, ColRev].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            ws.Row(filaEnc).Height = 20;

            // Como la tabla dinámica: departamento/ciudad/cliente/dirección solo cuando cambian
            int fila = filaEnc + 1, n = 1;
            string depAnt = null, ciuAnt = null, cliAnt = null, dirAnt = null;
            foreach (var d in data)
            {
                string direccion = LimpiarDireccion(d.Direccion);
                bool cambiaDep = d.Departamento != depAnt;
                bool cambiaCiu = cambiaDep || d.Ciudad != ciuAnt;
                bool cambiaCli = cambiaCiu || d.NombreCliente != cliAnt;
                bool cambiaDir = cambiaCli || direccion != dirAnt;   // un mismo cliente puede tener varias tiendas

                int idx = n++;
                ws.Cells[fila, ColNum].Value = idx;
                if (cambiaDep) ws.Cells[fila, ColDep].Value = d.Departamento;
                if (cambiaCiu) ws.Cells[fila, ColCiu].Value = d.Ciudad;
                if (cambiaCli) ws.Cells[fila, ColCli].Value = d.NombreCliente;
                if (cambiaDir) ws.Cells[fila, ColDir].Value = direccion;
                ws.Cells[fila, ColPed].Value = d.PedidoVenta;
                ws.Cells[fila, ColAlb].Value = d.Albaran;
                ws.Cells[fila, ColFac].Value = d.Factura;
                ws.Cells[fila, ColLis].Value = d.ListaEmpaque;
                ws.Cells[fila, ColCajas].Value = d.Cajas;
                ws.Cells[fila, ColUnid].Value = d.Unidades;
                ws.Cells[fila, ColRev].Value = "[   ]";

                var filaRango = ws.Cells[fila, 1, fila, Columnas];
                filaRango.Style.Fill.PatternType = ExcelFillStyle.Solid;
                filaRango.Style.Fill.BackgroundColor.SetColor(idx % 2 == 0 ? BgLight : Color.White);   // filas alternas
                if (cambiaCli && fila > filaEnc + 1)
                {
                    // separador suave entre clientes
                    filaRango.Style.Border.Top.Style = ExcelBorderStyle.Thin;
                    filaRango.Style.Border.Top.Color.SetColor(Borde);
                }

                depAnt = d.Departamento; ciuAnt = d.Ciudad; cliAnt = d.NombreCliente; dirAnt = direccion;
                fila++;
            }
            int filaFin = fila - 1;

            if (filaFin > filaEnc)
            {
                var det = ws.Cells[filaEnc + 1, 1, filaFin, Columnas];
                det.Style.VerticalAlignment = ExcelVerticalAlignment.Top;
                det.Style.WrapText = true;
                det.Style.Font.Size = 8.5f;
                ws.Cells[filaEnc + 1, ColNum, filaFin, ColNum].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                ws.Cells[filaEnc + 1, ColNum, filaFin, ColNum].Style.Font.Color.SetColor(Gris);
                ws.Cells[filaEnc + 1, ColRev, filaFin, ColRev].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                ws.Cells[filaEnc + 1, ColCajas, filaFin, ColUnid].Style.Numberformat.Format = "#,##0";
                ws.Cells[filaEnc + 1, ColCli, filaFin, ColCli].Style.Font.Bold = true;
                ws.Cells[filaEnc + 1, ColDir, filaFin, ColDir].Style.Font.Color.SetColor(Gris);
            }
            // borde inferior de la tabla
            ws.Cells[Math.Max(filaFin, filaEnc), 1, Math.Max(filaFin, filaEnc), Columnas].Style.Border.Bottom.Style = ExcelBorderStyle.Medium;
            ws.Cells[Math.Max(filaFin, filaEnc), 1, Math.Max(filaFin, filaEnc), Columnas].Style.Border.Bottom.Color.SetColor(Navy);

            // ===================== TOTALES =====================
            // Fórmulas: si el usuario corrige cantidades, el total se recalcula
            fila++;
            string lc = ExcelCellAddress.GetColumnLetter(ColCajas), lu = ExcelCellAddress.GetColumnLetter(ColUnid);
            var etTotal = ws.Cells[fila, ColAlb, fila, ColLis];
            etTotal.Merge = true;
            ws.Cells[fila, ColAlb].Value = "TOTAL GENERAL";
            etTotal.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            etTotal.Style.Font.Color.SetColor(Navy);
            if (filaFin > filaEnc)
            {
                ws.Cells[fila, ColCajas].Formula = $"SUM({lc}{filaEnc + 1}:{lc}{filaFin})";
                ws.Cells[fila, ColUnid].Formula = $"SUM({lu}{filaEnc + 1}:{lu}{filaFin})";
            }
            else { ws.Cells[fila, ColCajas].Value = 0; ws.Cells[fila, ColUnid].Value = 0; }
            ws.Cells[fila, ColCajas].Style.Font.Color.SetColor(Navy);
            ws.Cells[fila, ColUnid].Style.Font.Color.SetColor(Orange);
            var tot = ws.Cells[fila, ColAlb, fila, ColUnid];
            tot.Style.Font.Bold = true;
            tot.Style.Font.Size = 10;
            ws.Cells[fila, ColCajas, fila, ColUnid].Style.Numberformat.Format = "#,##0";
            ws.Row(fila).Height = 18;

            // ===================== OBSERVACIONES =====================
            fila += 2;
            var obsTit = ws.Cells[fila, 1, fila, Columnas];
            obsTit.Merge = true;
            ws.Cells[fila, 1].Value = "OBSERVACIONES";
            obsTit.Style.Font.Bold = true;
            obsTit.Style.Font.Size = 8;
            obsTit.Style.Font.Color.SetColor(Navy);
            obsTit.Style.Fill.PatternType = ExcelFillStyle.Solid;
            obsTit.Style.Fill.BackgroundColor.SetColor(BgLight);
            obsTit.Style.Border.Top.Style = ExcelBorderStyle.Medium;
            obsTit.Style.Border.Top.Color.SetColor(Orange);
            var obs = ws.Cells[fila + 1, 1, fila + 3, Columnas];
            obs.Merge = true;
            obs.Style.Fill.PatternType = ExcelFillStyle.Solid;
            obs.Style.Fill.BackgroundColor.SetColor(BgLight);
            obs.Style.VerticalAlignment = ExcelVerticalAlignment.Top;
            obs.Style.WrapText = true;

            // ===================== FIRMAS =====================
            fila += 6;
            int filaLinea = fila;
            ws.Row(filaLinea).Height = 42;   // espacio para firmar
            foreach (var fm in Firmas)
            {
                var linea = ws.Cells[fila, fm.C1, fila, fm.C2];
                if (fm.C2 > fm.C1) linea.Merge = true;
                linea.Style.Border.Bottom.Style = ExcelBorderStyle.Medium;
                linea.Style.Border.Bottom.Color.SetColor(Navy);

                var t = ws.Cells[fila + 1, fm.C1, fila + 1, fm.C2];
                if (fm.C2 > fm.C1) t.Merge = true;
                ws.Cells[fila + 1, fm.C1].Value = fm.Titulo;
                t.Style.Font.Bold = true;
                t.Style.Font.Color.SetColor(Navy);
                t.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            }
            int ultimaFila = fila + 1;

            // ===================== IMPRESIÓN =====================
            var ps = ws.PrinterSettings;
            ps.Orientation = eOrientation.Landscape;
            ps.PaperSize = ePaperSize.Letter;
            ps.FitToPage = true;
            ps.FitToWidth = 1;
            ps.FitToHeight = 0;
            ps.RepeatRows = ws.Cells[$"{filaEnc}:{filaEnc}"];
            ps.PrintArea = ws.Cells[1, 1, ultimaFila, Columnas];
            ps.LeftMargin = ps.RightMargin = 0.45m;
            ps.TopMargin = 0.5m;
            ps.BottomMargin = 0.6m;
            ps.HorizontalCentered = true;
            ws.HeaderFooter.OddFooter.CenteredText = "&8&K64748BPágina &P de &N";
            ws.HeaderFooter.OddFooter.LeftAlignedText = $"&8&K64748BDeclaración de Envío · {pais} · {ubicacion} · {fechaTexto}";
            ws.HeaderFooter.OddFooter.RightAlignedText = "&8&K64748BIntermoda Honduras S.A. de C.V.";
            ws.View.FreezePanes(filaEnc + 1, 1);

            return package.GetAsByteArray();
        }

        private static void AgregarTexto(ExcelRichTextCollection rt, string texto, Color color)
        {
            var t = rt.Add(texto);
            t.Bold = true;
            t.Size = 22;
            t.FontName = "Arial";   // igual que la nota de despacho (Arial trae la Ʌ)
            t.Color = color;
        }

        // Recuadro con borde izquierdo de color y fondo claro (como en la nota de despacho)
        private static void Recuadro(ExcelWorksheet ws, int fila, int c1, int c2, Color acento, string titulo, (string Etiqueta, string Valor)[] lineas)
        {
            var area = ws.Cells[fila, c1, fila + lineas.Length, c2];
            area.Style.Fill.PatternType = ExcelFillStyle.Solid;
            area.Style.Fill.BackgroundColor.SetColor(BgLight);
            ws.Cells[fila, c1, fila + lineas.Length, c1].Style.Border.Left.Style = ExcelBorderStyle.Thick;
            ws.Cells[fila, c1, fila + lineas.Length, c1].Style.Border.Left.Color.SetColor(acento);

            var t = ws.Cells[fila, c1, fila, c2];
            t.Merge = true;
            ws.Cells[fila, c1].Value = titulo;
            t.Style.Font.Bold = true;
            t.Style.Font.Size = 8;
            t.Style.Font.Color.SetColor(Navy);

            for (int i = 0; i < lineas.Length; i++)
            {
                int r = fila + 1 + i;
                ws.Cells[r, c1].Value = lineas[i].Etiqueta;
                ws.Cells[r, c1].Style.Font.Color.SetColor(Gris);
                // la etiqueta ocupa una o dos columnas según el ancho del bloque
                int cVal = c1 + (c2 - c1 >= 4 ? 2 : 1);
                if (c1 + 1 < cVal) ws.Cells[r, c1, r, cVal - 1].Merge = true;
                var v = ws.Cells[r, cVal, r, c2];
                v.Merge = true;
                ws.Cells[r, cVal].Value = lineas[i].Valor;
                v.Style.Font.Bold = true;
                v.Style.Font.Color.SetColor(Navy);
            }
        }

        // La dirección de AX viene en varias líneas y con comas sobrantes: se deja en una sola línea
        private static string LimpiarDireccion(string direccion)
        {
            if (string.IsNullOrWhiteSpace(direccion)) return "";
            var partes = direccion.Replace("\r", "").Split('\n')
                .Select(p => p.Trim().Trim(',').Trim())
                .Where(p => p.Length > 0);
            return string.Join(", ", partes);
        }

        /// <summary>Nombre de archivo seguro: "Declaracion Envio Honduras Entregado Baem 1 2026-11-20.xlsx".</summary>
        public static string NombreArchivo(string pais, string ubicacion, string fecha)
        {
            string nombre = $"Declaracion Envio {pais} {ubicacion} {fecha}";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) nombre = nombre.Replace(c, '-');
            return nombre.Trim() + ".xlsx";
        }
    }
}
