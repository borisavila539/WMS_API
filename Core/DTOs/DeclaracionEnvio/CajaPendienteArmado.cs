namespace Core.DTOs.DeclaracionEnvio
{
    // Fila de SP_GetBoxesReservedPendientes: caja escaneada en Declaracion de Envio
    // que no esta (o esta desactualizada) en IMAllBoxesReserved.
    public class CajaPendienteArmado
    {
        public string Boxnum { get; set; }
    }
}
