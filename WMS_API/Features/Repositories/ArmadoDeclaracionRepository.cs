using Core.DTOs.DeclaracionEnvio;
using Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Threading.Tasks;
using WMS_API.Features.SegundoPlano;
using WMS_API.Features.Utilities;

namespace WMS_API.Features.Repositories
{
    // Acceso a SQL del armado en segundo plano de Declaracion de Envio (BD de piso, IMAplicativos).
    // Sin estado: se puede capturar desde el BackgroundService (singleton).
    public class ArmadoDeclaracionRepository : IArmadoDeclaracionRepository
    {
        private readonly string _connectionStringPiso;
        private readonly int _timeoutSegundos;

        public ArmadoDeclaracionRepository(IConfiguration configuracion, IOptions<OpcionesArmadoDeclaracion> opciones)
        {
            _connectionStringPiso = configuracion.GetConnectionString("IMAplicativos");
            _timeoutSegundos = opciones.Value.TimeoutSegundos;
        }

        public async Task ArmarCaja(string boxNum)
        {
            var parametros = new List<SqlParameter>
            {
                new SqlParameter("@boxNum", SqlDbType.VarChar, 50) { Value = boxNum }
            };

            // Dynamic porque el SP no devuelve filas: no hace falta DTO.
            await new ExecuteProcedure(_connectionStringPiso)
                .ExecuteStoredProcedureDynamic("[SP_RefreshBoxReserved]", parametros, _timeoutSegundos);
        }

        public async Task<List<CajaPendienteArmado>> GetCajasPendientes(int ventanaMinutos, int maximo)
        {
            var parametros = new List<SqlParameter>
            {
                new SqlParameter("@ventanaMinutos", SqlDbType.Int) { Value = ventanaMinutos },
                new SqlParameter("@maximo", SqlDbType.Int) { Value = maximo }
            };

            return await new ExecuteProcedure(_connectionStringPiso)
                .ExecuteStoredProcedureList<CajaPendienteArmado>("[SP_GetBoxesReservedPendientes]", parametros, _timeoutSegundos);
        }
    }
}
