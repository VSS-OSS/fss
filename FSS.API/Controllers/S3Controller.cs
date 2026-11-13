using FSS.API.Base;
using FSS.API.Utility;
using Inventec.Common.Logging;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Web.Http;

namespace FSS.API.Controllers
{
    /// <summary>Ket qua soi mot URL S3: du de biet file doc duoc hay khong va vuong o dau.</summary>
    public class S3ProbeResult
    {
        public string Input;
        public bool IsS3Url;
        public string ObjectKey;

        /// <summary>Duong dan ma client se GET vao FSS de doc file nay.</summary>
        public string ReadUrl;

        public bool ExistsOnS3;

        /// <summary>Kich thuoc tren S3, -1 neu chua co object.</summary>
        public long LengthOnS3;

        /// <summary>Con nam trong hang doi cho day len S3 hay khong.</summary>
        public bool PendingInSpool;

        /// <summary>Da len S3 nhung van con ban tren dia theo so S3LocalCopyStore (che do PhysicalAndS3).</summary>
        public bool HasLocalCopy;

        public string LocalFilePath;
        public bool LocalFileExists;

        /// <summary>FSS co tra duoc file nay ve cho client khong (tren S3 hoac con ban tam tren dia).</summary>
        public bool Readable;

        public string Config;
        public string LastError;
        public string Error;
    }

    /// <summary>
    /// Cua doc file luu tren S3.
    ///
    /// Vi sao can controller nay: URL cua file tren S3 duoc luu vao CSDL cua client duoi dang "\S3\{key}".
    /// Inventec.Fss.Client.FileDownload coi moi URL bat dau bang "\" la duong dan tinh va GET thang vao
    /// BASE_URI + url. Nho route "S3/{*key}" ben duoi, duong GET do van chay dung ma khong phai sua
    /// mot dong nao trong thu vien client hay trong cac backend dang dung FSS.
    ///
    /// Bucket S3 luon o che do private: moi luot doc deu di qua FSS chu khong bao gio lo dia chi S3 ra ngoai.
    /// </summary>
    public class S3Controller : BaseApiController
    {
        /// <summary>Tra ve noi dung file theo object key. Route: GET /S3/{key}</summary>
        [HttpGet]
        [ActionName("Get")]
        public HttpResponseMessage Get(string key)
        {
            string objectKey = S3KeyBuilder.Sanitize(key);
            if (objectKey == null)
            {
                LogSystem.Error("Doc S3 that bai: object key khong hop le. key=" + (key ?? "(null)"));
                return Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid object key.");
            }

            try
            {
                string contentType;
                MemoryStream stream = S3StorageService.ResolveStream(objectKey, out contentType);
                if (stream == null)
                {
                    // Den duoc day nghia la dinh tuyen da dung; 404 o day la do object that su khong co tren S3.
                    LogSystem.Error("Doc S3 that bai: khong co object tren S3 va cung khong con ban tam tren dia. key="
                        + objectKey + "; " + S3Setting.DescribeForLog());
                    return Request.CreateResponse(HttpStatusCode.NotFound, "File not found.");
                }

                if (String.IsNullOrWhiteSpace(contentType))
                {
                    contentType = S3StorageService.GetContentType(objectKey);
                }

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK);
                response.Content = new StreamContent(stream);
                response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                response.Content.Headers.ContentLength = stream.Length;
                LogSystem.Info(String.Format("Da tra file tu S3. key={0}; bytes={1}", objectKey, stream.Length));
                return response;
            }
            catch (Exception ex)
            {
                LogSystem.Error("Doc S3 loi. key=" + objectKey);
                LogSystem.Error(ex);
                return Request.CreateResponse(HttpStatusCode.InternalServerError, "Error reading file.");
            }
        }

        /// <summary>
        /// Soi mot URL da luu trong CSDL de biet FSS co doc duoc file hay khong, KHONG tai file ve.
        /// Route: GET /api/S3/Probe?url=\S3\emr\default\2026\09\16\hs001\abc.pdf
        /// Nhan ca URL dang \S3\{key} lan object key tran.
        ///
        /// Dung de tach bach hai loai 404:
        /// - Probe bao ExistsOnS3 = true ma client van 404 => loi dinh tuyen IIS, khong phai loi S3.
        /// - Probe bao ExistsOnS3 = false => object khong co tren bucket, xem lai duong ghi.
        /// </summary>
        [HttpGet]
        [ActionName("Probe")]
        public ApiResult Probe(string url)
        {
            S3ProbeResult probe = new S3ProbeResult();
            probe.Input = url;
            probe.Config = S3Setting.DescribeForLog();

            try
            {
                probe.IsS3Url = S3KeyBuilder.IsS3Url(url);
                probe.ObjectKey = probe.IsS3Url ? S3KeyBuilder.FromUrl(url) : S3KeyBuilder.Sanitize(url);

                if (probe.ObjectKey == null)
                {
                    probe.Error = "Khong doc duoc object key tu gia tri truyen vao.";
                    return new ApiResult(probe, this.ActionContext);
                }

                probe.ReadUrl = "/S3/" + probe.ObjectKey;

                S3SpoolItem pending = S3SpoolStore.Find(probe.ObjectKey);
                if (pending != null)
                {
                    probe.PendingInSpool = true;
                    probe.LocalFilePath = pending.LocalFilePath;
                    probe.LocalFileExists = !String.IsNullOrWhiteSpace(pending.LocalFilePath) && File.Exists(pending.LocalFilePath);
                    probe.LastError = pending.LastError;
                }
                else
                {
                    // Che do PhysicalAndS3: file da len S3 nen khong con trong hang doi, nhung ban tren dia
                    // van con. Khong tra so ban sao thi Probe bao khong co ban tren dia trong khi file
                    // dang nam ngay do.
                    S3LocalCopyItem localCopy = S3LocalCopyStore.Find(probe.ObjectKey);
                    if (localCopy != null)
                    {
                        probe.HasLocalCopy = true;
                        probe.LocalFilePath = localCopy.LocalFilePath;
                        probe.LocalFileExists = !String.IsNullOrWhiteSpace(localCopy.LocalFilePath) && File.Exists(localCopy.LocalFilePath);
                    }
                }

                long length = S3FileService.GetLength(probe.ObjectKey);
                probe.ExistsOnS3 = length >= 0;
                probe.LengthOnS3 = length;
                probe.Readable = probe.ExistsOnS3 || probe.LocalFileExists;
            }
            catch (Exception ex)
            {
                probe.Error = ex.Message;
                LogSystem.Error(ex);
            }

            LogSystem.Info("Probe S3: " + Newtonsoft.Json.JsonConvert.SerializeObject(probe));
            return new ApiResult(probe, this.ActionContext);
        }

        /// <summary>
        /// Tinh trang hang doi day len S3. Route: GET /api/S3/Status
        /// Dung cho giam sat va canh bao: Alert = true nghia la co file un lai qua lau hoac da het luot thu.
        /// </summary>
        [HttpGet]
        [ActionName("Status")]
        public ApiResult Status()
        {
            try
            {
                return new ApiResult(S3SpoolStore.GetStatus(), this.ActionContext);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return new ApiResult(null, this.ActionContext);
            }
        }

        /// <summary>
        /// Chuyen MOT file cu tu dia len S3. Route: POST /api/S3/Migrate
        /// Body: { "ApiData": "\\Upload\\EMR\\HS001\\abc.pdf" }
        /// Khong xoa file cu. Ben goi cap nhat URL moi vao CSDL roi moi goi PurgeLocal.
        /// </summary>
        [HttpPost]
        [ActionName("Migrate")]
        public ApiResult Migrate(ApiParam<string> param)
        {
            try
            {
                if (param == null || String.IsNullOrWhiteSpace(param.ApiData))
                {
                    return new ApiResult(null, this.ActionContext);
                }

                string requestedKey = Request.Headers.Contains(Constant.HEADER_OBJECT_KEY)
                    ? Request.Headers.GetValues(Constant.HEADER_OBJECT_KEY).FirstOrDefault()
                    : null;

                return new ApiResult(S3MigrationService.Migrate(param.ApiData, requestedKey), this.ActionContext);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return new ApiResult(null, this.ActionContext);
            }
        }

        /// <summary>
        /// Xoa ban cu tren dia sau khi da doi soat. Route: POST /api/S3/PurgeLocal
        /// Body: { "ApiData": "\\Upload\\EMR\\HS001\\abc.pdf" }, header fss-object-key la key tren S3.
        /// Ham tu doi soat lai kich thuoc tren S3 truoc khi xoa; chua dat thi tu choi xoa.
        /// </summary>
        [HttpPost]
        [ActionName("PurgeLocal")]
        public ApiResult PurgeLocal(ApiParam<string> param)
        {
            try
            {
                if (param == null || String.IsNullOrWhiteSpace(param.ApiData))
                {
                    return new ApiResult(false, this.ActionContext);
                }

                string objectKey = Request.Headers.Contains(Constant.HEADER_OBJECT_KEY)
                    ? Request.Headers.GetValues(Constant.HEADER_OBJECT_KEY).FirstOrDefault()
                    : null;

                return new ApiResult(S3MigrationService.PurgeLocal(param.ApiData, objectKey), this.ActionContext);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return new ApiResult(false, this.ActionContext);
            }
        }

        /// <summary>
        /// Chay ngay mot luot day lai hang doi, khong cho den chu ky quet. Route: POST /api/S3/Retry
        /// Dung khi ket noi S3 vua duoc khoi phuc va can dua het file ton dong len ngay.
        /// </summary>
        [HttpPost]
        [ActionName("Retry")]
        public ApiResult Retry()
        {
            try
            {
                int uploaded = S3SpoolRetryWorker.RunOnce();
                LogSystem.Info("Chay day lai S3 theo yeu cau, so file da len: " + uploaded);
                return new ApiResult(uploaded, this.ActionContext);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return new ApiResult(-1, this.ActionContext);
            }
        }
    }
}
