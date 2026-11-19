using Core.DTOs.ClaseRespuesta;
using Core.DTOs.EtiquetaUnidad;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Core.Interfaces
{
    public interface IIM_WMS_EtiquetaUnidadRepository
    {
        Task<Respuesta<List<EtiquetaUnidadTipoDto>>> ObtenerTipos();
        Task<Respuesta<List<EtiquetaUnidadSkuDto>>> BuscarArticulo(string ean, string articulo, string color, string talla, string patron);
        Task<Respuesta<EtiquetaUnidadDatosDto>> ObtenerDatos(string ean);
        Task<Respuesta<ImprimirEtiquetaUnidadResponse>> Imprimir(ImprimirEtiquetaUnidadRequest request);
    }
}
