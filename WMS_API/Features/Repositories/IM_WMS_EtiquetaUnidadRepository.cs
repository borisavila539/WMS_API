using Core.DTOs.ClaseRespuesta;
using Core.DTOs.EtiquetaUnidad;
using Core.Interfaces;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using WMS_API.Features.Utilities;

// Las pruebas unitarias (WMS_API.Tests) usan AplicarEstilo, que es interno
[assembly: InternalsVisibleTo("WMS_API.Tests")]

namespace WMS_API.Features.Repositories
{
    // Reimpresion de etiquetas de UNIDAD (pieza) por articulo + color + talla (EAN).
    // Cada etiqueta lleva un serial nuevo (rango propio 90,000,000+) y queda en
    // IM_WMS_EtiquetaUnidad_Impresion. Formatos A-F: ver Documentacion\Etiqueta Unidad.
    public class IM_WMS_EtiquetaUnidadRepository : IIM_WMS_EtiquetaUnidadRepository
    {
        private const int PuertoZebra = 9100;
        private static readonly string[] Formatos = { "A", "B", "C", "D", "E", "F" };
        private readonly string _connectionString;

        public IM_WMS_EtiquetaUnidadRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("IMFinanzas");
        }

        public async Task<Respuesta<List<EtiquetaUnidadTipoDto>>> ObtenerTipos()
        {
            try
            {
                var filas = await new ExecuteProcedure(_connectionString).ExecuteStoredProcedureList<EtiquetaUnidadTipoCasillaFilaDto>(
                    "[dbo].[IM_WMS_EtiquetaUnidad_Tipos]", new List<SqlParameter>());

                var tipos = filas
                    .GroupBy(f => new { f.TipoId, f.Nombre, f.Ayuda, f.Orden })
                    .OrderBy(g => g.Key.Orden)
                    .Select(g => new EtiquetaUnidadTipoDto
                    {
                        TipoId = g.Key.TipoId,
                        Nombre = g.Key.Nombre,
                        Ayuda = g.Key.Ayuda,
                        Casillas = g.OrderBy(f => f.Posicion)
                                    .Select(f => new EtiquetaUnidadCasillaDto { Largo = f.Largo, Etiqueta = f.Etiqueta, Valor = f.Valor, Fijo = f.Fijo })
                                    .ToList()
                    })
                    .ToList();

                return Respuesta<List<EtiquetaUnidadTipoDto>>.Ok(tipos);
            }
            catch (Exception ex)
            {
                return Respuesta<List<EtiquetaUnidadTipoDto>>.Error(MensajeSql(ex));
            }
        }

        public async Task<Respuesta<List<EtiquetaUnidadSkuDto>>> BuscarArticulo(string ean, string articulo, string color, string talla, string patron)
        {
            if (string.IsNullOrWhiteSpace(ean) && string.IsNullOrWhiteSpace(articulo) && string.IsNullOrWhiteSpace(patron))
                return Respuesta<List<EtiquetaUnidadSkuDto>>.Error("Escanee el codigo de barras o escriba el articulo / estilo.");

            static object Valor(string v) => string.IsNullOrWhiteSpace(v) ? DBNull.Value : v.Trim();

            try
            {
                var filas = await new ExecuteProcedure(_connectionString).ExecuteStoredProcedureList<EtiquetaUnidadSkuDto>(
                    "[dbo].[IM_WMS_EtiquetaUnidad_BuscarArticulo]",
                    new List<SqlParameter>
                    {
                        new SqlParameter("@EAN", Valor(ean)),
                        new SqlParameter("@Articulo", Valor(articulo)),
                        new SqlParameter("@Color", Valor(color)),
                        new SqlParameter("@Talla", Valor(talla)),
                        new SqlParameter("@Patron", Valor(patron))
                    });

                if (filas.Count == 0)
                    return Respuesta<List<EtiquetaUnidadSkuDto>>.Error("No se encontro ningun articulo con esos datos en AX. Revise el codigo, el color o la talla.");

                return Respuesta<List<EtiquetaUnidadSkuDto>>.Ok(filas);
            }
            catch (Exception ex)
            {
                return Respuesta<List<EtiquetaUnidadSkuDto>>.Error(MensajeSql(ex));
            }
        }

        public async Task<Respuesta<EtiquetaUnidadDatosDto>> ObtenerDatos(string ean)
        {
            if (string.IsNullOrWhiteSpace(ean))
                return Respuesta<EtiquetaUnidadDatosDto>.Error("Falta el EAN.");

            try
            {
                var filas = await new ExecuteProcedure(_connectionString).ExecuteStoredProcedureList<EtiquetaUnidadDatosDto>(
                    "[dbo].[IM_WMS_EtiquetaUnidad_ObtenerDatos]",
                    new List<SqlParameter> { new SqlParameter("@EAN", ean.Trim()) });

                if (filas.Count == 0)
                    return Respuesta<EtiquetaUnidadDatosDto>.Error($"El EAN {ean.Trim()} no existe en AX.");

                return Respuesta<EtiquetaUnidadDatosDto>.Ok(filas[0]);
            }
            catch (Exception ex)
            {
                return Respuesta<EtiquetaUnidadDatosDto>.Error(MensajeSql(ex));
            }
        }

        private const int MaxEtiquetasPorOrden = 200;

        public async Task<Respuesta<ImprimirEtiquetaUnidadResponse>> Imprimir(ImprimirEtiquetaUnidadRequest request)
        {
            if (request == null)
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("Falta el EAN.");

            // Varias tallas (Items) o una sola (EAN + Cantidad)
            var items = (request.Items != null && request.Items.Count > 0)
                ? request.Items.Where(i => !string.IsNullOrWhiteSpace(i.EAN) && i.Cantidad > 0).ToList()
                : new List<ImprimirEtiquetaUnidadItem> { new ImprimirEtiquetaUnidadItem { EAN = request.EAN, Cantidad = request.Cantidad } };
            if (items.Count == 0 || items.Any(i => string.IsNullOrWhiteSpace(i.EAN)))
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("Falta el EAN o la cantidad de las tallas.");
            if (items.Sum(i => i.Cantidad) > MaxEtiquetasPorOrden)
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error($"Son {items.Sum(i => i.Cantidad)} etiquetas; el maximo por orden es {MaxEtiquetasPorOrden}.");

            string formato = (request.Formato ?? "").Trim().ToUpperInvariant();
            if (!Formatos.Contains(formato))
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("Seleccione el formato de etiqueta.");
            if (string.IsNullOrWhiteSpace(request.Impresora))
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("Seleccione la impresora.");
            if (string.IsNullOrWhiteSpace(request.Usuario))
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("Falta el usuario.");

            var procedimiento = new ExecuteProcedure(_connectionString);
            var etiquetas = new List<EtiquetaUnidadGeneradaDto>();
            var rangos = new List<(int Desde, int Hasta)>();   // Id generados por talla, para confirmar

            // Se generan todas las tallas primero; si alguna falla no se imprime nada.
            foreach (var item in items)
            {
                try
                {
                    var parametros = new List<SqlParameter>
                    {
                        new SqlParameter("@EAN", item.EAN.Trim()),
                        new SqlParameter("@Formato", formato),
                        new SqlParameter("@Cantidad", item.Cantidad),
                        new SqlParameter("@UnidadesPaquete", (object)request.UnidadesPaquete ?? DBNull.Value),
                        new SqlParameter("@Usuario", request.Usuario.Trim()),
                        new SqlParameter("@Impresora", request.Impresora.Trim())
                    };

                    var generadas = await procedimiento.ExecuteStoredProcedureList<EtiquetaUnidadGeneradaDto>("[dbo].[IM_WMS_EtiquetaUnidad_Generar]", parametros);
                    if (generadas.Count > 0)
                    {
                        etiquetas.AddRange(generadas);
                        rangos.Add((generadas.Min(e => e.Id), generadas.Max(e => e.Id)));
                    }
                }
                catch (Exception ex)
                {
                    string talla = items.Count > 1 ? $" (codigo de barras {item.EAN})" : "";
                    return Respuesta<ImprimirEtiquetaUnidadResponse>.Error(MensajeSql(ex) + talla);
                }
            }

            if (etiquetas.Count == 0)
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error("No se generaron etiquetas.");

            if (!string.IsNullOrWhiteSpace(request.Estilo))
                etiquetas.ForEach(e => AplicarEstilo(e, request.Estilo.Trim()));

            string zpl = ConstruirZpl(etiquetas, request.Impresora.Trim());

            try
            {
                using (var tcpClient = new TcpClient())
                {
                    var conexion = tcpClient.ConnectAsync(request.Impresora.Trim(), PuertoZebra);
                    if (await Task.WhenAny(conexion, Task.Delay(4000)) != conexion)
                        return Respuesta<ImprimirEtiquetaUnidadResponse>.Error($"No se pudo conectar con la impresora {request.Impresora}. Verifique que este encendida y en red.");
                    await conexion;

                    using (NetworkStream stream = tcpClient.GetStream())
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(zpl);
                        await stream.WriteAsync(bytes, 0, bytes.Length);
                        await stream.FlushAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                return Respuesta<ImprimirEtiquetaUnidadResponse>.Error($"Error al enviar a la impresora {request.Impresora}: {ex.Message}");
            }

            foreach (var (desde, hasta) in rangos)
            {
                try
                {
                    await procedimiento.ExecuteStoredProcedureDynamic("[dbo].[IM_WMS_EtiquetaUnidad_ConfirmarImpresion]", new List<SqlParameter>
                    {
                        new SqlParameter("@IdDesde", desde),
                        new SqlParameter("@IdHasta", hasta)
                    });
                }
                catch
                {
                    // La etiqueta ya salio impresa; solo queda sin marcar en la bitacora.
                }
            }

            var respuesta = new ImprimirEtiquetaUnidadResponse
            {
                Cantidad = etiquetas.Count,
                SerialDesde = etiquetas.Min(e => e.Serial),
                SerialHasta = etiquetas.Max(e => e.Serial),
                ConQR = !string.IsNullOrEmpty(etiquetas[0].CodigoQR)
            };

            return Respuesta<ImprimirEtiquetaUnidadResponse>.Ok(respuesta, $"Se enviaron {etiquetas.Count} etiqueta(s) a la impresora.");
        }

        // El estilo editado reemplaza el del formato elegido (en E es el texto de STYLE:).
        // En F el codigo base (VI184) no se modifica: siempre sale de la OP o de AX.
        internal static void AplicarEstilo(EtiquetaUnidadGeneradaDto e, string estilo)
        {
            switch ((e.Formato ?? "A").ToUpperInvariant())
            {
                case "B": e.EstiloB = estilo; break;
                case "C": e.EstiloC = estilo; break;
                case "D": e.EstiloD = estilo; break;
                case "E": e.Articulo = estilo; break;
                case "F": break;
                default: e.EstiloA = estilo; break;
            }
        }

        // ------------------------------------------------------------------ ZPL
        // Rollo de etiquetas de 1 x 1.5 pulg, 3 a lo ancho, texto girado (^A0R): mismo
        // rollo, margenes y separacion que las etiquetas de precio
        // (IM_WMS_GeneracionPrecioYCodigosRepository: imprimirEtiquetaNormal / imprimirEtiquetaXs).
        //   10.1.1.114  300 dpi  primera etiqueta en x = 915, separacion 335 puntos
        //   10.1.1.86   203 dpi  primera etiqueta en x = 615, separacion 227 puntos
        //   otras       203 dpi  primera etiqueta en x = 700, separacion 227 puntos
        // Los disenos estan en puntos de 203 dpi; en 300 dpi se escalan.
        private const string ImpresoraNormal = "10.1.1.114";
        private const string ImpresoraXs86 = "10.1.1.86";

        public static string ConstruirZpl(List<EtiquetaUnidadGeneradaDto> etiquetas, string impresora)
        {
            bool dpi300 = impresora == ImpresoraNormal;
            int inicio = dpi300 ? 915 + 50 : (impresora == ImpresoraXs86 ? 615 : 700) + 30;  // borde superior del texto
            int separacion = dpi300 ? 335 : 227;
            double escala = dpi300 ? 335.0 / 227.0 : 1.0;
            string encabezado = dpi300 ? "^XA^CI28^FWN^PW1200^PR2" : "^XA^CI28^MD5^PRC^FWN";

            var z = new StringBuilder();
            for (int i = 0; i < etiquetas.Count; i++)
            {
                int columna = i % 3;
                if (columna == 0) z.Append(encabezado);

                var lienzo = new Lienzo(z, inicio - columna * separacion, escala);
                var e = etiquetas[i];
                switch ((e.Formato ?? "A").ToUpperInvariant())
                {
                    case "B": FormatoB(lienzo, e); break;
                    case "C": FormatoC(lienzo, e); break;
                    case "D": FormatoD(lienzo, e); break;
                    case "E": FormatoE(lienzo, e); break;
                    case "F": FormatoF(lienzo, e); break;
                    default: FormatoA(lienzo, e); break;
                }

                if (columna == 2 || i == etiquetas.Count - 1) z.Append("^XZ");
            }
            return z.ToString();
        }

        // Area util a lo largo de la etiqueta (ajustada con la prueba impresa del 2026-11-18):
        // y = 24 (con 15 se cortaba la primera letra) hasta ~y = 264 (con el QR terminando en
        // 272 salia cortado contra el borde derecho). El QR va de 172 a 254.
        private const int Izq = 24;
        private const int Ancho = 240;   // Izq .. 264
        private const int QrY = 172;
        private const int AnchoIzqQr = 140;  // textos a la izquierda del QR: Izq .. 164

        // A - contratistas: descripcion, composicion, color, estilo, talla y Uds a la izquierda del QR,
        // EAN abajo (los digitos debajo de las barras largas) y la sigla debajo del QR.
        private static void FormatoA(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            c.Texto(2, Izq, 18, 15, L(e.Descripcion), Ancho);
            c.Texto(22, Izq, 14, 12, L(e.Composicion), Ancho);
            c.Texto(38, Izq, 16, 13, $"Color: {L(e.ColorId)} - {L(e.ColorNombre)}", Ancho);
            c.Texto(62, Izq, 18, 15, "Estilo:");
            c.Texto(58, 80, 26, 20, L(e.EstiloA), 88);
            c.Texto(92, Izq, 18, 15, "Talla:");
            c.Texto(88, 80, 28, 24, TallaImpresa(e), 36);
            c.Texto(88, 118, 30, 26, e.UnidadesPaquete.ToString(), 24, 'R');
            c.Texto(98, 144, 20, 14, "Uds");
            c.Qr(56, QrY, L(e.CodigoQR));
            c.Ean13(140, Izq, 28, e.EAN);
            c.DigitosEan(170, Izq, 20, 18, e.EAN, primeroAfuera: false);
            c.Texto(146, 224, 20, 18, L(e.Sigla));
        }

        // B - Serigrafia: estilo = articulo sin prefijo, OP, color, descripcion, Pr, composicion, EAN, lote, talla y AX.
        private static void FormatoB(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            c.Texto(2, Izq, 16, 13, "Estilo:");
            c.Texto(0, 78, 20, 16, L(e.EstiloB), 186);
            c.Texto(24, Izq, 16, 13, "Color:");
            c.Texto(26, 140, 13, 11, L(e.WorkOrderId), 124, 'R');
            c.Texto(42, Izq, 17, 14, $"{L(e.ColorId)} -  {Corto(L(e.ColorNombre).ToUpperInvariant(), 16)}", AnchoIzqQr);
            c.Texto(62, Izq, 13, 11, Corto(L(e.Descripcion), 25), AnchoIzqQr);
            c.Texto(78, Izq + 6, 13, 11, "Pr");
            c.Texto(94, Izq, 13, 11, L(e.Composicion), AnchoIzqQr);
            c.Qr(44, QrY, L(e.CodigoQR));
            c.Ean13(128, Izq, 28, e.EAN);
            c.DigitosEan(158, Izq, 19, 17, e.EAN, primeroAfuera: false);
            c.Texto(180, Izq, 13, 12, L(e.Lote), 100);
            c.Texto(132, 222, 15, 13, "Talla:");
            c.Texto(150, 226, 24, 20, TallaImpresa(e), 38);
            c.Texto(176, 250, 11, 10, "AX");
        }

        // C - PEPE calceta/tobillera: PEPE., estilo y color (hasta 2 lineas) a la izquierda del QR;
        // descripcion (+ "3 Pack") a lo ancho debajo del QR; EAN con digitos estandar y talla abajo.
        // En calcetas en paquete la talla impresa es el rango (7-9), no la de AX (3-Pack-D).
        private static void FormatoC(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            c.Texto(0, Izq, 30, 26, "PEPE.", AnchoIzqQr, 'C');
            c.Texto(32, Izq, 16, 16, L(e.EstiloC), AnchoIzqQr, 'C');
            // Colores largos (BLANCO PLANTILLA GRIS/GRISHL/NEGRO): 2 lineas y letra minima de 9,
            // si aun no cabe se corta al final como en la etiqueta original.
            c.Texto(52, Izq, 13, 11, Corto($"Color:{L(e.ColorId)} {L(e.ColorNombre)}", ColorMaxC), AnchoIzqQr, 'C', lineas: 2, anchoMinimo: 9);
            c.Qr(0, QrY, L(e.CodigoQR));
            c.Texto(86, Izq, 14, 14, DescripcionConPack(e), Ancho, 'C');
            c.Ean13(104, 36, 34, e.EAN);
            c.DigitosEan(140, 36, 19, 17, e.EAN);
            c.Texto(162, Izq, 18, 16, $"Talla:{TallaImpresa(e)}", 200, 'C');
        }

        // Caracteres que caben en 2 lineas de 140 puntos con letra de ancho 9 (A0 ~ 0.58 x ancho)
        private const int ColorMaxC = 53;

        internal static string TallaImpresa(EtiquetaUnidadGeneradaDto e) =>
            string.IsNullOrWhiteSpace(e.TallaEtiqueta) ? L(e.Talla) : e.TallaEtiqueta.Trim();

        // "TOBILLERA MUJER CORTA" + "3 Pack"; si la descripcion ya dice PACK no se repite
        internal static string DescripcionConPack(EtiquetaUnidadGeneradaDto e)
        {
            string d = L(e.Descripcion);
            string p = L(e.Pack);
            if (p.Length == 0 || d.ToUpperInvariant().Replace(" ", "").Contains("PACK")) return d;
            return $"{d} {p}".Trim();
        }

        // D - PEPE camisa (sin QR): PEPE., descripcion, EAN con digitos estandar, estilo | talla, color.
        private static void FormatoD(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            c.Texto(2, Izq, 34, 30, "PEPE.", Ancho, 'C');
            c.Texto(38, Izq, 18, 15, L(e.Descripcion), Ancho, 'C');
            c.Ean13(60, 57, 52, e.EAN);
            c.DigitosEan(114, 57, 19, 17, e.EAN);
            c.Texto(138, Izq, 18, 15, $"Estilo:{L(e.EstiloD)}", 160);
            c.Texto(138, 190, 18, 15, $"Talla:{TallaImpresa(e)}", 74);
            c.Texto(160, Izq, 18, 15, $"Color:{L(e.ColorNombre)}", Ancho);
        }

        // E - STYLE/COLOR/SIZE (sin QR): articulo, color, talla y codigo de barras EAN13 con digitos.
        // (Code128 con 13 digitos mide ~246 puntos y no cabia en el area util.)
        private static void FormatoE(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            c.Texto(8, Izq, 18, 15, $"STYLE:{L(e.Articulo)}", Ancho, 'C');
            c.Texto(32, Izq, 18, 15, $"COLOR: {L(e.ColorNombre).ToUpperInvariant()}", Ancho, 'C');
            c.Texto(56, Izq, 26, 22, $"SIZE: {TallaImpresa(e)}", Ancho, 'C');
            c.Ean13(90, 57, 46, e.EAN);
            c.DigitosEan(138, 57, 20, 18, e.EAN);
        }

        // F - Pantalon (Denim, etiqueta colgante), sin sombreado ni circulo: marca, "Talla" y la talla en
        // texto normal; codigo base (VI184), 3 ultimos grupos del articulo, EAN13 con digitos, articulo
        // completo, OP (sin la linea) y referencia (4862-26). Sin QR.
        private static void FormatoF(Lienzo c, EtiquetaUnidadGeneradaDto e)
        {
            string marca = L(e.Marca).ToUpperInvariant() == "PEPE" || string.IsNullOrEmpty(e.Marca) ? "PEPE." : L(e.Marca).ToUpperInvariant();
            c.Texto(4, Izq + 8, 26, 24, marca, 120);
            c.Texto(9, 150, 20, 18, "Talla", 60);
            c.Texto(3, 212, 28, 24, TallaImpresa(e), 52);
            c.Texto(40, Izq, 22, 20, L(e.CodigoBase), Ancho, 'C');
            c.Texto(66, Izq, 20, 18, L(e.EstiloF), Ancho, 'C');
            c.Ean13(90, 57, 32, e.EAN);
            c.DigitosEan(124, 57, 17, 15, e.EAN);
            c.Texto(146, Izq, 17, 15, L(e.Articulo), Ancho, 'C');
            string op = L(e.WorkOrderId);
            if (op.Contains(' ')) op = op.Substring(0, op.IndexOf(' '));
            c.Texto(166, Izq, 16, 14, $"{op}   {L(e.Referencia)}".Trim(), Ancho, 'C');
        }

        // Etiqueta en el rollo de 3: "d" = distancia desde el borde superior de la etiqueta
        // hacia abajo, "y" = posicion a lo largo de la etiqueta (1.5 pulg). Con ^A0R el texto
        // queda girado y su parte de arriba mira hacia x mayor.
        private sealed class Lienzo
        {
            private readonly StringBuilder _z;
            private readonly int _arriba;
            private readonly double _escala;

            public Lienzo(StringBuilder z, int arriba, double escala)
            {
                _z = z;
                _arriba = arriba;
                _escala = escala;
            }

            private int S(double v) => (int)Math.Round(v * _escala);
            private int X(int d, int alto) => _arriba - S(d) - alto;

            // inverso = texto blanco sobre fondo negro (^FR)
            // lineas > 1: el texto puede partirse en varias lineas (^FB) dentro de "espacio";
            // el bloque ocupa lineas x alto hacia abajo desde d.
            public void Texto(int d, int y, int alto, int ancho, string texto, int espacio = 0, char justificar = 'L',
                              bool inverso = false, int lineas = 1, int anchoMinimo = 8)
            {
                if (string.IsNullOrEmpty(texto)) return;
                if (lineas < 1) lineas = 1;
                if (espacio > 0) Ajustar(texto, espacio * lineas, ref alto, ref ancho, anchoMinimo);
                // Si con todo el texto cabe en menos lineas se usan solo las necesarias
                if (lineas > 1 && espacio > 0)
                    lineas = Math.Max(1, Math.Min(lineas, (int)Math.Ceiling(texto.Length * ancho * 0.58 / espacio)));
                _z.Append($"^FO{X(d, S(alto) * lineas)},{S(y)}^A0R,{S(alto)},{S(ancho)}");
                if (espacio > 0) _z.Append($"^FB{S(espacio)},{lineas},0,{justificar}");
                if (inverso) _z.Append("^FR");
                _z.Append($"^FD{texto}^FS");
            }

            // Recuadro negro relleno: "alto" hacia abajo desde d, "largo" a lo largo de la etiqueta
            public void Recuadro(int d, int y, int alto, int largo)
            {
                int a = S(alto);
                _z.Append($"^FO{X(d, a)},{S(y)}^GB{a},{S(largo)},{a}^FS");
            }

            // Circulo: relleno blanco (sobre fondo negro) o solo contorno negro
            public void Circulo(int d, int y, int diametro, bool relleno = true)
            {
                int dm = S(diametro);
                _z.Append(relleno
                    ? $"^FO{X(d, dm)},{S(y)}^GC{dm},{(dm + 1) / 2},W^FS"
                    : $"^FO{X(d, dm)},{S(y)}^GC{dm},2,B^FS");
            }

            // Si el texto no cabe (A0 ~ 0.58 x ancho por caracter) se achica la letra parejo: el ancho
            // nunca queda menor que el 80% del alto, porque la letra angosta y alta se ve apretada.
            private static void Ajustar(string texto, int espacio, ref int alto, ref int ancho, int anchoMinimo = 8)
            {
                double necesario = texto.Length * ancho * 0.58;
                if (necesario <= espacio) return;
                ancho = Math.Max(anchoMinimo, (int)(ancho * espacio / necesario));
                if (ancho < alto * 0.8) alto = Math.Max(10, (int)(ancho / 0.8));
            }

            public void Ean13(int d, int y, int alto, string ean)
            {
                int modulo = _escala > 1.2 ? 3 : 2;
                _z.Append($"^FO{X(d, S(alto))},{S(y)}^BY{modulo}^BER,{S(alto)},N,N^FD{Ean12(ean)}^FS");
            }

            // Digitos del EAN13 en formato estandar, en los espacios entre las barras largas
            // (guardas) para que no queden tapados: 1er digito antes del codigo, luego 6 + 6.
            // yBarra = la misma "y" con que se dibujo el Ean13 (el primer digito va a su izquierda).
            // primeroAfuera = false: el codigo empieza en el margen y no hay espacio a su izquierda,
            // asi que el primer digito va junto al primer grupo ("7 425860").
            public void DigitosEan(int d, int yBarra, int alto, int ancho, string ean, bool primeroAfuera = true)
            {
                string s = new string((ean ?? "").Where(char.IsDigit).ToArray());
                if (s.Length != 13) { Texto(d, yBarra, alto, ancho, s); return; }
                int m = _escala > 1.2 ? 3 : 2;   // ancho de modulo real en puntos
                int y0 = S(yBarra);
                if (primeroAfuera)
                {
                    TextoReal(d, y0 - 9 * m, alto, ancho, s.Substring(0, 1), 8 * m, 'R');
                    TextoReal(d, y0 + 3 * m, alto, ancho, s.Substring(1, 6), 42 * m, 'C');
                }
                else
                    TextoReal(d, y0 + 3 * m, alto, ancho, $"{s[0]} {s.Substring(1, 6)}", 42 * m, 'C');
                TextoReal(d, y0 + 50 * m, alto, ancho, s.Substring(7, 6), 42 * m, 'C');
            }

            // Igual que Texto pero con "y" y espacio ya en puntos reales (sin escalar)
            private void TextoReal(int d, int yReal, int alto, int ancho, string texto, int espacioReal, char justificar)
            {
                int h = S(alto), w = S(ancho);
                Ajustar(texto, espacioReal, ref h, ref w);
                _z.Append($"^FO{X(d, h)},{yReal}^A0R,{h},{w}^FB{espacioReal},1,0,{justificar}^FD{texto}^FS");
            }

            public void Qr(int d, int y, string datos)
            {
                if (string.IsNullOrEmpty(datos)) return;
                int aumento = _escala > 1.2 ? 3 : 2;
                int tamano = ModulosQr(datos.Length) * aumento;
                _z.Append($"^FO{X(d, tamano)},{S(y)}^BQN,2,{aumento}^FDMA,{datos}^FS");
            }

            // Version QR en modo byte con correccion M -> modulos por lado
            private static int ModulosQr(int largo)
            {
                int[] capacidad = { 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 };
                int version = Array.FindIndex(capacidad, c => c >= largo) + 1;
                return 17 + 4 * (version == 0 ? 10 : version);
            }
        }

        private static string Ean12(string ean)
        {
            string digitos = new string((ean ?? "").Where(char.IsDigit).ToArray());
            return digitos.Length >= 12 ? digitos.Substring(0, 12) : digitos;
        }

        private static string Corto(string valor, int largo) => valor.Length > largo ? valor.Substring(0, largo) : valor;

        private static string L(string valor) => (valor ?? "").Replace("^", "").Replace("~", "").Trim();

        private static string MensajeSql(Exception ex)
        {
            for (var actual = ex; actual != null; actual = actual.InnerException)
            {
                if (actual is SqlException sql)
                    return sql.Message;
            }
            return ex.Message;
        }
    }
}
