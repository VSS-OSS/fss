using System;
using System.Collections.Generic;
using System.Web.Http;
using System.Web.Http.Cors;
using System.Web.Mvc;

namespace FSS.API
{
    public static class WebApiConfig
    {
        public static void Register(HttpConfiguration config)
        {
            config.EnableCors();

            // Route doc file tren S3. Phai dang ky TRUOC DefaultApi vi key co nhieu cap duong dan.
            // Giu duoc route nay nghia la cac client cu (GET thang BASE_URI + "\S3\{key}") chay khong can sua.
            config.Routes.MapHttpRoute(
                name: "S3Object",
                routeTemplate: "S3/{*key}",
                defaults: new { controller = "S3", action = "Get" }
            );

            config.Routes.MapHttpRoute(
                 name: "DefaultApi",
                 routeTemplate: "api/{controller}/{action}/{id}",
                 defaults: new { id = RouteParameter.Optional }
             );
            AreaRegistration.RegisterAllAreas();
        }
    }
}
