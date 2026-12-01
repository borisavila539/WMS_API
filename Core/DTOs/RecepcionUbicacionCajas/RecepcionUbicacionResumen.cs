using System.Collections.Generic;

namespace Core.DTOs.RecepcionUbicacionCajas
{
    // Tarjetas de Recepción Ubicación Cajas (DENIM, TP y MB): totales y detalle por talla
    public class RecepcionUbicacionResumen
    {
        public int Cajas { get; set; }
        public int Unidades { get; set; }
        public List<IM_WMS_TP_DetalleCajasResumen> Tallas { get; set; } = new List<IM_WMS_TP_DetalleCajasResumen>();
    }
}
