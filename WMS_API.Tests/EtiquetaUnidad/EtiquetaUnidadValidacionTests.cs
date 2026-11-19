using Core.DTOs.EtiquetaUnidad;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Threading.Tasks;
using WMS_API.Features.Repositories;
using Xunit;

namespace WMS_API.Tests.EtiquetaUnidad
{
    // Validaciones del repositorio que ocurren antes de ir a la base o a la impresora.
    public class EtiquetaUnidadValidacionTests
    {
        private static IM_WMS_EtiquetaUnidadRepository Repositorio()
        {
            // Cadena invalida a proposito: estas pruebas no deben llegar a la base
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { ["ConnectionStrings:IMFinanzas"] = "Server=no-existe;Database=x;Connect Timeout=1" })
                .Build();
            return new IM_WMS_EtiquetaUnidadRepository(config);
        }

        private static ImprimirEtiquetaUnidadRequest Request() => new ImprimirEtiquetaUnidadRequest
        {
            EAN = "7424667593072",
            Formato = "A",
            Cantidad = 1,
            Usuario = "PRUEBA",
            Impresora = "127.0.0.1"
        };

        [Fact]
        public async Task Imprimir_sin_request_da_error()
        {
            var r = await Repositorio().Imprimir(null);
            Assert.False(r.Exito);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Z")]
        public async Task Imprimir_con_formato_invalido_da_error(string formato)
        {
            var req = Request();
            req.Formato = formato;
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
            Assert.Contains("formato", r.Mensaje);
        }

        [Fact]
        public async Task Imprimir_sin_impresora_da_error()
        {
            var req = Request();
            req.Impresora = " ";
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
            Assert.Contains("impresora", r.Mensaje);
        }

        [Fact]
        public async Task Imprimir_sin_usuario_da_error()
        {
            var req = Request();
            req.Usuario = null;
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
            Assert.Contains("usuario", r.Mensaje);
        }

        [Fact]
        public async Task Imprimir_sin_EAN_da_error()
        {
            var req = Request();
            req.EAN = "";
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
            Assert.Contains("EAN", r.Mensaje);
        }

        [Fact]
        public async Task Varias_tallas_mas_de_200_etiquetas_da_error()
        {
            var req = Request();
            req.Items = new List<ImprimirEtiquetaUnidadItem>
            {
                new ImprimirEtiquetaUnidadItem { EAN = "7424667593072", Cantidad = 150 },
                new ImprimirEtiquetaUnidadItem { EAN = "7424667593089", Cantidad = 60 }
            };
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
            Assert.Contains("210", r.Mensaje);
            Assert.Contains("200", r.Mensaje);
        }

        [Fact]
        public async Task Varias_tallas_todas_en_cero_da_error()
        {
            var req = Request();
            req.Items = new List<ImprimirEtiquetaUnidadItem>
            {
                new ImprimirEtiquetaUnidadItem { EAN = "7424667593072", Cantidad = 0 }
            };
            var r = await Repositorio().Imprimir(req);
            Assert.False(r.Exito);
        }

        [Fact]
        public async Task Buscar_sin_EAN_articulo_ni_patron_da_error_sin_ir_a_la_base()
        {
            var r = await Repositorio().BuscarArticulo(null, " ", "GI", "L", "");
            Assert.False(r.Exito);
            Assert.Contains("codigo de barras", r.Mensaje);
        }

        [Fact]
        public async Task ObtenerDatos_sin_EAN_da_error()
        {
            var r = await Repositorio().ObtenerDatos("");
            Assert.False(r.Exito);
        }
    }
}
