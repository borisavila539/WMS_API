using Core.DTOs;
using Core.DTOs.ClaseRespuesta;
using Core.DTOs.UbiacacionRollos;
using Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace WMS_API.Controllers
{
    
    [Route("api/[controller]")]
    [ApiController]
    public class WMS_UbicacionRollosController : ControllerBase
    {
        private readonly IWMS_UbiacionRollosRepository _ubiacionRollosRepository;
        private readonly IAX _AX;

        public WMS_UbicacionRollosController(IWMS_UbiacionRollosRepository ubiacionRollosRepository, IAX AX)
        {
            _ubiacionRollosRepository = ubiacionRollosRepository;
            _AX = AX;
        }

        [HttpGet("ExistenciaUbicacion/{ubicacion}/{almacen}")]
        public async Task<ActionResult<RespuestaExistenciaUbicacion>> GetExistenciaUbiacion(string ubicacion, string almacen)
        {
            var resp = await _ubiacionRollosRepository.GetExistenciaUbiacion(ubicacion, almacen);
            return Ok(resp);
        }

        [HttpPost("AgregarUbicacionRollos/{Empresa}/{Ubicacion}/{Almacen}/{Pasillo}")]
        public async Task<ActionResult<Respuesta<string>>> AgregarNuevaUbicacion(string Empresa, string Ubicacion, string Almacen, string Pasillo)
        {
            var resp = await _AX.AgregarNuevaUbicacion(Empresa, Ubicacion, Almacen, Pasillo);
            return Ok(resp);
        }
        [HttpPost("CambiarUbiacionRollos")]
        public async Task<ActionResult<Respuesta<string>>> CambiarUbiacionRollos([FromBody] List<MovimientoRolloDto> rollosAMover)
        {
            var rechazo = await ValidarRollosNoEstenEnDiarioAbierto(rollosAMover);
            if (rechazo != null) return Ok(rechazo);

            var resp = await _AX.RegistrarMovimientoRollosEnDiario(rollosAMover);
            return Ok(resp);
        }

        [HttpPost("AgregarLineasADiarioRollos/{journalId}")]
        public async Task<ActionResult<string>> AgregarLineasADiarioRollos(string journalId, [FromBody] List<MovimientoRolloDto> rollosAMover)
        {
            var rechazo = await ValidarRollosNoEstenEnDiarioAbierto(rollosAMover);
            if (rechazo != null) return Ok(rechazo);

            var resp = await _AX.AgregarLineasADiarioRollos(journalId, rollosAMover);
            return Ok(resp);
        }

        /// <summary>
        /// Evita que un rollo quede en dos diarios de transferencia: rechaza la solicitud si un rollo viene
        /// repetido en la lista o ya está en un diario abierto. Devuelve el mensaje "E ..." o null si todo está bien.
        /// </summary>
        private async Task<string> ValidarRollosNoEstenEnDiarioAbierto(List<MovimientoRolloDto> rollosAMover)
        {
            if (rollosAMover == null || rollosAMover.Count == 0) return null;

            var codigos = rollosAMover
                .Select(r => (r.CodigoBarraRollo ?? string.Empty).Trim())
                .Where(c => c.Length > 0)
                .ToList();

            var repetidosEnLista = codigos
                .GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            if (repetidosEnLista.Any())
            {
                return $"E Rollos repetidos en la lista: {string.Join(", ", repetidosEnLista)}. No se registró nada.";
            }

            var enDiarioAbierto = new List<string>();
            foreach (var codigo in codigos)
            {
                var diarios = await _ubiacionRollosRepository.ValidarRolloRepetidoEnInventario(
                    new ValidarRolloRepetidoRequestDto { NumeroSerie = codigo });

                if (diarios.Any())
                {
                    enDiarioAbierto.Add($"Rollo {codigo}: {string.Join(", ", diarios.Select(d => d.NumeroDiario).Distinct())}");
                }
            }

            if (enDiarioAbierto.Any())
            {
                return "E Estos rollos ya están en un diario abierto. No se registró nada:\n" + string.Join("\n", enDiarioAbierto);
            }

            return null;
        }

        [HttpPost("EliminarLineaDiarioRollos/{journalId}/{lineNum}")]
        public async Task<ActionResult<string>> EliminarLineaDiarioRollos(string journalId, int lineNum, [FromQuery] string empresa = "IMHN")
        {
            var resp = await _AX.EliminarLineaDiarioRollos(journalId, lineNum, empresa);
            return Ok(resp);
        }

        [HttpPost("PostearDiarioRollos/{journalId}")]
        public async Task<ActionResult<string>> PostearDiarioRollos(string journalId, [FromQuery] string empresa = "IMHN")
        {
            var resp = await _AX.PostearDiarioRollos(journalId, empresa);
            return Ok(resp);
        }
        [HttpGet("ConsultarRolloCambioUbicacion/{rolloId}")]
        public async Task<ActionResult<RespuestaConsultarRollo>> ConsultarRolloCambioUbiacion(string rolloId)
        {
            var resp = await _ubiacionRollosRepository.GetRolloParaCambioDeUbiacion(rolloId);
            return Ok(resp);
        }

        [HttpPost("validar-rollo-repetido")]
        public async Task<IActionResult> ValidarRolloRepetido([FromBody] ValidarRolloRepetidoRequestDto request)
        {
            try
            {
                List<ValidarRolloRepetidoDto> diariosDuplicados =
                    await _ubiacionRollosRepository.ValidarRolloRepetidoEnInventario(request);

                if (diariosDuplicados.Any())
                {
                    return Ok(new
                    {
                        esDuplicado = true,
                        mensaje = "El rollo ya está registrado en uno o más diarios abiertos de transferencia.",
                        diarios = diariosDuplicados
                    });
                }

                return Ok(new
                {
                    esDuplicado = false,
                    mensaje = "El rollo está disponible para ser procesado.",
                    diarios = new List<ValidarRolloRepetidoDto>()
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { mensaje = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { mensaje = "Ocurrió un error interno al validar el rollo en el inventario.", detalle = ex.Message });
            }
        }
        [HttpPost("RegistrarCambioUbicacionRollos")]
        public async Task<ActionResult<Respuesta<string>>> RegistrarCambioUbicacionRollos([FromBody] List<MovimientoRolloDto> rollosAMover)
        {
            var rechazo = await ValidarRollosNoEstenEnDiarioAbierto(rollosAMover);
            if (rechazo != null) return Ok(rechazo);

            var resp = await _AX.RegistrarMovimientoRollosEnDiario(rollosAMover);
            return Ok(resp);
        }

        [HttpGet("GetConsultarRollosPorUbicacion/{almacen}/{ubicacion}")]
        public async Task<ActionResult<RespuestaExistenciaUbicacion>> GetConsultarRollosPorUbicacion(string almacen, string ubicacion)
        {
            var resp = await _ubiacionRollosRepository.GetConsultarRollosPorUbicacion(almacen, ubicacion);
            return Ok(resp);
        }

        [HttpGet("ConsultarInventarioRollosPorAlmacen/{almacen}")]
        public async Task<ActionResult<List<InventarioRolloPorAlmacenDto>>> ConsultarInventarioRollosPorAlmacen(string almacen)
        {
            var resp = await _ubiacionRollosRepository.ConsultarInventarioRollosPorAlmacen(almacen);
            return Ok(resp);
        }

        [HttpGet("GetDiariosMovimientoPendientes")]
        public async Task<ActionResult<List<DiarioMovimientoPendienteDto>>> GetDiariosMovimientoPendientes()
        {
            var resp = await _ubiacionRollosRepository.ObtenerDiariosMovimientoPendientes();
            return Ok(resp);
        }

        [HttpGet("GetDetalleDiarioMovimiento/{journalId}")]
        public async Task<ActionResult<List<DetalleDiarioMovimientoDto>>> GetDetalleDiarioMovimiento(string journalId)
        {
            try
            {
                var resp = await _ubiacionRollosRepository.ObtenerDetalleDiarioMovimiento(journalId);
                return Ok(resp);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    Success = false,
                    Message = ex.InnerException?.Message ?? ex.Message
                });
            }
        }
    }
}
