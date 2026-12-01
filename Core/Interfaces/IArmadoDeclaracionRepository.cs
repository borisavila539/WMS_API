using Core.DTOs.DeclaracionEnvio;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Core.Interfaces
{
    // Armado en segundo plano de las cajas escaneadas en Declaracion de Envio
    // (cache IMAllBoxesReserved). Lo usa ArmadoDeclaracionService.
    public interface IArmadoDeclaracionRepository
    {
        // SP_RefreshBoxReserved @boxNum: arma la caja contra AX en IMAllBoxesReserved.
        Task ArmarCaja(string boxNum);

        // SP_GetBoxesReservedPendientes: cajas escaneadas en la ventana que no estan armadas.
        Task<List<CajaPendienteArmado>> GetCajasPendientes(int ventanaMinutos, int maximo);
    }
}
