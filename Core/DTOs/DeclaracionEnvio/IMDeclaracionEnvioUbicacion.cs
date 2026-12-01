namespace Core.DTOs.DeclaracionEnvio
{
    // Ubicaciones con cajas para un país y fecha (desplegable del reporte de Declaración de Envío)
    public class IMDeclaracionEnvioUbicacion
    {
        public string Ubicacion { get; set; }
        public int Cajas { get; set; }
        public int Unidades { get; set; }
    }
}
