using Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using System;
using WMS_API.Features.Repositories;
using WMS_API.Features.SegundoPlano;

namespace WMS_API
{
    public class Startup
    {
        readonly string CorsOrigins = "AllowAnyCorsPolicy";

        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddCors(options =>
            {
                options.AddPolicy(name: CorsOrigins,
                                    builder =>
                                    {
                                        builder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
                                    });
            });

            services.AddControllers();
            services.AddTransient<IWMSRepository, WMSRepository>();
            services.AddTransient<IAX, AXRepository>();
            services.AddTransient<IWMSCAEXRepository, WMSCAEXRepository>();
            services.AddTransient<IWMSMBRespository, WMSMBRepository>();
            services.AddTransient<IMWMS_RecTelaRepository, MWMS_RecTelaRepository>();
            services.AddTransient<IIM_PrepEnvOpRepository, IM_PrepEnvOpRepository>();
            services.AddTransient<IWMSSerigrafiaRepository, WMSSerigrafiaReposotory>();
            services.AddTransient<IWMSRecepcionYUbicacionAX, WMSRecepcionYUbicacionAXRepository>();
            services.AddTransient<IimpresionEtiquetaRepository, ImpresionEtiquetaRepository>();
            services.AddTransient<IWMS_UbiacionRollosRepository, WMS_UbicacionRollosRepository>();
            services.AddTransient<IDiseñoEtiquetaRepository, DiseñoEtiquetaRepository>();
            services.AddTransient<IIM_WMS_DespachoPTRepository,IM_WMS_DespachoPTRepository>();
            services.AddTransient<IIM_WMS_GeneracionPrecioYCodigosRepository, IM_WMS_GeneracionPrecioYCodigosRepository>();
            services.AddTransient<IIM_WMS_InventarioMovimientosRepository, IM_WMS_InventarioMovimientosRepository>();
            services.AddTransient<IIM_WMS_RecepcionFacturasCDRepository, IM_WMS_RecepcionFacturasCDRepository>();
            services.AddTransient<IIM_WMS_AuditoriaInternaRepository, IM_WMS_AuditoriaInternaRepository>();
            services.AddTransient<IIM_WMS_EtiquetaUnidadRepository, IM_WMS_EtiquetaUnidadRepository>();

            // Declaracion de Envio: el escaneo solo guarda la caja y el armado contra AX corre en segundo plano.
            services.Configure<OpcionesArmadoDeclaracion>(Configuration.GetSection(OpcionesArmadoDeclaracion.Seccion));
            services.AddSingleton<IColaArmadoDeclaracion, ColaArmadoDeclaracion>();
            services.AddTransient<IArmadoDeclaracionRepository, ArmadoDeclaracionRepository>();
            services.AddHostedService<ArmadoDeclaracionService>();
            // Tiempo para vaciar la cola al reciclar: algo menos que shutdownTimeLimit de ANCM (10 s)
            // para que el aviso de cajas pendientes alcance a registrarse antes de que IIS mate el proceso.
            services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(8));

            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo { Title = "WMS_API", Version = "v1" });
            });
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
                app.UseSwagger();
                app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "WMS_API v1"));
            }

            app.UseHttpsRedirection();

            app.UseCors(CorsOrigins);

            app.UseRouting();

            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }
    }
}
