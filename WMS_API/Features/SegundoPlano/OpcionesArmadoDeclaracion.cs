namespace WMS_API.Features.SegundoPlano
{
    // Seccion "ArmadoDeclaracion" de appsettings. Los valores por defecto viven aqui,
    // asi que no hace falta declarar la seccion para usar el comportamiento normal.
    // Rollback rapido: "ArmadoDeclaracion": { "Habilitado": false } y reciclar el app pool.
    public class OpcionesArmadoDeclaracion
    {
        public const string Seccion = "ArmadoDeclaracion";

        // false = el escaneo arma en linea como antes (@armar = 1); no se encola ni se barre.
        public bool Habilitado { get; set; } = true;

        // Consumidores en paralelo; una misma caja cae siempre en la misma particion.
        public int Particiones { get; set; } = 2;

        public int CapacidadPorParticion { get; set; } = 500;

        // CommandTimeout de SP_RefreshBoxReserved y SP_GetBoxesReservedPendientes.
        public int TimeoutSegundos { get; set; } = 30;

        // Cada cuanto se re-encolan las cajas sin armar. 0 = sin barrido.
        public int BarridoMinutos { get; set; } = 5;

        public int VentanaMinutos { get; set; } = 120;

        public int MaximoPorBarrido { get; set; } = 200;
    }
}
