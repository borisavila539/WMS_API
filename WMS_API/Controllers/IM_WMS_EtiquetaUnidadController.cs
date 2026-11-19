using Core.DTOs.EtiquetaUnidad;
using Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;

namespace WMS_API.Controllers
{
    // Reimpresion de etiquetas de UNIDAD (pieza) - WMSAPP, modulo Diseno e Impresion
    [Route("api/[controller]")]
    [ApiController]
    public class IM_WMS_EtiquetaUnidadController : ControllerBase
    {
        private readonly IIM_WMS_EtiquetaUnidadRepository _repository;

        public IM_WMS_EtiquetaUnidadController(IIM_WMS_EtiquetaUnidadRepository repository)
        {
            _repository = repository;
        }

        // GET api/IM_WMS_EtiquetaUnidad/Tipos  (tipos de articulo con sus casillas)
        [HttpGet("Tipos")]
        public async Task<IActionResult> Tipos()
        {
            var respuesta = await _repository.ObtenerTipos();
            return respuesta.Exito ? Ok(respuesta) : BadRequest(respuesta);
        }

        // GET api/IM_WMS_EtiquetaUnidad/BuscarArticulo?ean=...&articulo=KP995&color=GI&talla=L&patron=30 1 3 801 __ 0025
        // Todos opcionales, pero se necesita ean, articulo (codigo AX, como sale impreso, o el estilo) o patron (casillas)
        [HttpGet("BuscarArticulo")]
        public async Task<IActionResult> BuscarArticulo([FromQuery] string ean, [FromQuery] string articulo,
                                                        [FromQuery] string color, [FromQuery] string talla,
                                                        [FromQuery] string patron)
        {
            var respuesta = await _repository.BuscarArticulo(ean, articulo, color, talla, patron);
            return respuesta.Exito ? Ok(respuesta) : BadRequest(respuesta);
        }

        // GET api/IM_WMS_EtiquetaUnidad/ObtenerDatos?ean=7423353737646
        [HttpGet("ObtenerDatos")]
        public async Task<IActionResult> ObtenerDatos([FromQuery] string ean)
        {
            var respuesta = await _repository.ObtenerDatos(ean);
            return respuesta.Exito ? Ok(respuesta) : BadRequest(respuesta);
        }

        [HttpPost("Imprimir")]
        public async Task<IActionResult> Imprimir([FromBody] ImprimirEtiquetaUnidadRequest request)
        {
            var respuesta = await _repository.Imprimir(request);
            return respuesta.Exito ? Ok(respuesta) : BadRequest(respuesta);
        }
    }
}
