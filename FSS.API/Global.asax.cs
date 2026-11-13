using System;
using System.Web;
using System.Web.Http;
using System.Web.Mvc;
using System.Web.Optimization;
using System.Web.Routing;
using FSS.API.Utility;
using Inventec.Common.Logging;

namespace FSS.API
{
    // Note: For instructions on enabling IIS6 or IIS7 classic mode, 
    // visit http://go.microsoft.com/?LinkId=9394801

    public class WebApiApplication : System.Web.HttpApplication
    {
        protected void Application_Start()
        {
            try
            {
                log4net.Config.XmlConfigurator.Configure();

                AreaRegistration.RegisterAllAreas();
                WebApiConfig.Register(GlobalConfiguration.Configuration);
                FilterConfig.RegisterGlobalFilters(GlobalFilters.Filters);
                RouteConfig.RegisterRoutes(RouteTable.Routes);
                FolderHelper.Start();
                Base.S3SpoolRetryWorker.Start();
                LogSystem.Info("Application_Start. Time=" + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            }
            catch (Exception ex)
            {
                LogSystem.Info("Application_Start error: " + ex.Message + ". Time=" + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            }
        }
        /// <summary>
        /// Dua moi luot doc file tren S3 ve dung mot duong duy nhat: ~/api/S3/Get?key={key}
        ///
        /// Vi sao can: URL luu trong CSDL la "\S3\{key}". Inventec.Fss.Client.FileDownload thay URL bat dau
        /// bang dau gach nguoc thi GET thang BASE_URI + url, nen duong den may chu co hai diem de vo:
        ///   1. BASE_URI da co dau gach cheo o cuoi, ghep vao thanh hai dau gach: //S3/emr/...
        ///      (khi FSS nam trong virtual directory thi la /fss//S3/... chu khong phai //S3/...).
        ///   2. Key thuong co duoi .pdf/.jpg nen IIS giao request cho StaticFile roi tra 404 vi
        ///      khong co file that o do - tru khi ban trien khai co dung handler S3ObjectHandler.
        ///
        /// Viet lai duong dan ngay tu BeginRequest go ca hai: sau khi viet lai, request di vao
        /// ExtensionlessUrlHandler y het api/File/Download - duong von da chay duoc o moi ban trien khai.
        /// Route "S3/{*key}" va handler S3ObjectHandler van giu lai lam lop du phong.
        /// </summary>
        protected void Application_BeginRequest()
        {
            try
            {
                string objectKey = GetS3ObjectKey(CollapseSlashes(Request.Path));
                if (objectKey == null)
                {
                    return;
                }

                string appPath = Request.ApplicationPath;
                string prefix = String.IsNullOrEmpty(appPath) || appPath == "/" ? "" : appPath.TrimEnd('/');
                string target = prefix + "/api/S3/Get";

                string query = "key=" + HttpUtility.UrlEncode(objectKey);
                string existingQuery = Request.QueryString.ToString();
                if (!String.IsNullOrEmpty(existingQuery))
                {
                    query = query + "&" + existingQuery;
                }

                Context.RewritePath(target, String.Empty, query);
                LogSystem.Info("Dua duong doc S3 ve api: " + Request.Path + " -> " + target + "?key=" + objectKey);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
        }

        /// <summary>
        /// Ghi log khi mot luot doc S3 bi tra ve 404/403 ngay o muc IIS, tuc la chua vao den S3Controller.
        /// Doi chieu voi log cua S3Controller de biet 404 den tu dau:
        /// - Co dong nay, khong co dong cua controller => vo o dinh tuyen IIS.
        /// - Khong co dong nay => request da vao controller, 404 la do object khong co tren S3.
        /// </summary>
        protected void Application_EndRequest()
        {
            try
            {
                int status = Response.StatusCode;
                if (status != 404 && status != 403 && status != 405)
                {
                    return;
                }
                if (GetS3ObjectKey(CollapseSlashes(Request.Path)) == null
                    && (Request.Path == null || Request.Path.IndexOf("/api/S3/", StringComparison.OrdinalIgnoreCase) < 0))
                {
                    return;
                }

                LogSystem.Error(String.Format(
                    "IIS tra ve {0}.{1} cho duong doc S3 truoc khi vao Web API. path={2}; rawUrl={3}; handler={4}",
                    status, Response.SubStatusCode, Request.Path, Request.RawUrl,
                    Context.Handler == null ? "(chua map)" : Context.Handler.GetType().FullName));
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
        }

        /// <summary>Gop moi cum dau gach cheo lap lai thanh mot dau.</summary>
        private static string CollapseSlashes(string path)
        {
            if (String.IsNullOrEmpty(path))
            {
                return path;
            }
            string result = path;
            while (result.IndexOf("//", StringComparison.Ordinal) >= 0)
            {
                result = result.Replace("//", "/");
            }
            return result;
        }

        /// <summary>
        /// Tach object key tu mot duong dan doc S3, tinh theo goc ung dung nen dung ca khi
        /// FSS nam trong virtual directory. Tra ve null neu khong phai duong doc S3.
        /// </summary>
        private string GetS3ObjectKey(string collapsedPath)
        {
            if (String.IsNullOrEmpty(collapsedPath))
            {
                return null;
            }

            string appPath = Request.ApplicationPath;
            string relative = collapsedPath;
            if (!String.IsNullOrEmpty(appPath) && appPath.Length > 1
                && relative.StartsWith(appPath, StringComparison.OrdinalIgnoreCase))
            {
                relative = relative.Substring(appPath.Length);
            }
            if (!relative.StartsWith("/", StringComparison.Ordinal))
            {
                relative = "/" + relative;
            }

            if (!relative.StartsWith("/S3/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string key = relative.Substring(4).Trim('/');
            return key.Length == 0 ? null : key;
        }

        protected void Application_End()
        {
            FolderHelper.Stop();
            Base.S3SpoolRetryWorker.Stop();
            LogSystem.Info("Application_End");
        }
    }
}