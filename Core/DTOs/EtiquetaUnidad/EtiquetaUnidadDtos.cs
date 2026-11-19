using System.Collections.Generic;

namespace Core.DTOs.EtiquetaUnidad
{
    // Fila de SP IM_WMS_EtiquetaUnidad_Tipos (una por casilla)
    public class EtiquetaUnidadTipoCasillaFilaDto
    {
        public int TipoId { get; set; }
        public string Nombre { get; set; }
        public string Ayuda { get; set; }
        public int Orden { get; set; }
        public int Posicion { get; set; }
        public int Largo { get; set; }
        public string Etiqueta { get; set; }
        public string Valor { get; set; }
        public bool Fijo { get; set; }
    }

    // Tipo de articulo para buscar por casillas
    public class EtiquetaUnidadTipoDto
    {
        public int TipoId { get; set; }
        public string Nombre { get; set; }
        public string Ayuda { get; set; }
        public List<EtiquetaUnidadCasillaDto> Casillas { get; set; } = new List<EtiquetaUnidadCasillaDto>();
    }

    public class EtiquetaUnidadCasillaDto
    {
        public int Largo { get; set; }
        public string Etiqueta { get; set; }
        public string Valor { get; set; }
        public bool Fijo { get; set; }
    }

    // SKU de AX (SP IM_WMS_EtiquetaUnidad_BuscarArticulo)
    public class EtiquetaUnidadSkuDto
    {
        public string Articulo { get; set; }
        public string Descripcion { get; set; }
        public string ColorId { get; set; }
        public string ColorNombre { get; set; }
        public string Talla { get; set; }
        public string EAN { get; set; }
    }

    // Datos de la etiqueta de un EAN (SP IM_WMS_EtiquetaUnidad_ObtenerDatos)
    public class EtiquetaUnidadDatosDto
    {
        public string Articulo { get; set; }
        public string Descripcion { get; set; }
        public string ColorId { get; set; }
        public string ColorNombre { get; set; }
        public string Talla { get; set; }
        public string EAN { get; set; }
        public string Composicion { get; set; }
        public string EstiloA { get; set; }
        public string EstiloB { get; set; }
        public string EstiloC { get; set; }
        public string EstiloD { get; set; }
        public string WorkOrderId { get; set; }
        public string Lote { get; set; }
        public string Conjunto { get; set; }
        public string Empresa { get; set; }
        public string Sigla { get; set; }
        public string Referencia { get; set; }
        public string Proveedor { get; set; }
        public int UnidadesPaquete { get; set; }
        public string FormatoSugerido { get; set; }
        public string Categoria { get; set; }
        public string Subcategoria { get; set; }
        public string CodigoBase { get; set; }   // formato F: VI184
        public string Marca { get; set; }        // formato F: PEPE / MOTT & BOW
        public string EstiloF { get; set; }      // formato F: 03 184 0006
        public string TallaEtiqueta { get; set; } // talla impresa (calcetas en paquete: 3-Pack-D -> 7-9)
        public string Pack { get; set; }          // calcetas: '3 Pack' para la descripcion
        public int EtiquetasImpresas { get; set; }
    }

    // Etiqueta generada con serial nuevo (SP IM_WMS_EtiquetaUnidad_Generar)
    public class EtiquetaUnidadGeneradaDto
    {
        public int Id { get; set; }
        public long Serial { get; set; }
        public string Formato { get; set; }
        public string CodigoQR { get; set; }
        public string Articulo { get; set; }
        public string Descripcion { get; set; }
        public string ColorId { get; set; }
        public string ColorNombre { get; set; }
        public string Talla { get; set; }
        public string EAN { get; set; }
        public string Composicion { get; set; }
        public string EstiloA { get; set; }
        public string EstiloB { get; set; }
        public string EstiloC { get; set; }
        public string EstiloD { get; set; }
        public string WorkOrderId { get; set; }
        public string Lote { get; set; }
        public string Sigla { get; set; }
        public int UnidadesPaquete { get; set; }
        public string CodigoBase { get; set; }
        public string Marca { get; set; }
        public string EstiloF { get; set; }
        public string Referencia { get; set; }
        public string TallaEtiqueta { get; set; }  // la que se imprime; el QR lleva Talla (la de AX)
        public string Pack { get; set; }
    }

    // Una talla (EAN) con su cantidad de etiquetas
    public class ImprimirEtiquetaUnidadItem
    {
        public string EAN { get; set; }
        public int Cantidad { get; set; }
    }

    public class ImprimirEtiquetaUnidadRequest
    {
        public string EAN { get; set; }
        public string Formato { get; set; }
        public int Cantidad { get; set; }
        // Varias tallas a la vez (busqueda sin codigo de barras); si viene, reemplaza EAN/Cantidad
        public List<ImprimirEtiquetaUnidadItem> Items { get; set; }
        public int? UnidadesPaquete { get; set; }
        // Estilo a imprimir si el usuario lo corrigio (cada contratista lo imprime distinto)
        public string Estilo { get; set; }
        public string Usuario { get; set; }
        public string Impresora { get; set; }
    }

    public class ImprimirEtiquetaUnidadResponse
    {
        public int Cantidad { get; set; }
        public long SerialDesde { get; set; }
        public long SerialHasta { get; set; }
        public bool ConQR { get; set; }
    }
}
