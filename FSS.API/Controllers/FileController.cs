using FSS.API.Base;
using FSS.API.Utility;
using Inventec.Common.Logging;
using Inventec.Core;
using Inventec.Fss.Utility;
using MongoDB.Bson;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;

namespace FSS.API.Controllers
{
    public class FileController : BaseApiController
    {
        [HttpPost]
        [ActionName("Upload")]
        public Task<IEnumerable<FileUploadInfo>> Upload(bool keepOriginalFileName, bool noOverwrite = false)
        {
            try
            {
                if (!Request.Content.IsMimeMultipartContent())
                {
                    throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.NotAcceptable, "This request is not properly formatted"));
                }

                string clientCode = Request.Headers.GetValues(FssConstant.HEADER_CLIENT_CODE).FirstOrDefault();
                string fileStoreLocation = Request.Headers.Contains(FssConstant.HEADER_FILE_STORE_LOCATION) ? Request.Headers.GetValues(FssConstant.HEADER_FILE_STORE_LOCATION).FirstOrDefault() : null;
                string hstorageMode = Request.Headers.Contains(FssConstant.HEADER_STORAGE_MODE) && Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE) != null ? Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE).FirstOrDefault() : null;

                if (!FSS.API.Utility.Util.IsAllowedClientCode(clientCode))
                {
                    throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.Forbidden, "Client code is not allowed"));
                }

                if (!FSS.API.Utility.Util.IsValidPath(fileStoreLocation))
                {
                    throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.NotAcceptable, "File store location is not valid"));
                }

                string folderLocation = fileStoreLocation == null || fileStoreLocation.Trim().Equals("") ?
                    string.Format("\\{0}\\{1}", Constant.UPLOAD_FOLDER, clientCode) :
                    string.Format("\\{0}\\{1}\\{2}", Constant.UPLOAD_FOLDER, clientCode, fileStoreLocation.Trim());

                string path = HttpContext.Current.Server.MapPath(string.Format("~{0}", folderLocation));
                StorageMode storageMode = StorageModeUtil.GetRequestMode(hstorageMode, clientCode);

                // Object key do client chi dinh. Chi ap dung khi request chi co dung mot file.
                string requestedObjectKey = Request.Headers.Contains(Constant.HEADER_OBJECT_KEY)
                    ? Request.Headers.GetValues(Constant.HEADER_OBJECT_KEY).FirstOrDefault()
                    : null;

                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                }

                var streamProvider = new FileStreamProvider(path, keepOriginalFileName, noOverwrite);

                var task = Request.Content.ReadAsMultipartAsync(streamProvider).ContinueWith<IEnumerable<FileUploadInfo>>(t =>
                {
                    if (t.IsFaulted || t.IsCanceled)
                    {
                        if (t.Exception.InnerException.InnerException.InnerException.InnerException is HttpResponseException)
                        {
                            throw t.Exception.InnerException.InnerException.InnerException.InnerException;
                        }
                        throw new HttpResponseException(HttpStatusCode.InternalServerError);
                    }

                    var fileInfo = streamProvider.FileData.Select(i =>
                    {
                        var info = new FileInfo(i.LocalFileName);
                        string originalName = streamProvider.FILE_NAME_DIC[info.Name];
                        FileUploadInfo fui = new FileUploadInfo();
                        fui.OriginalName = originalName;
                        fui.Url = string.Format("{0}\\{1}", folderLocation, info.Name);

                        if (StorageModeUtil.UsesS3(storageMode))
                        {
                        try
                        {
                                // File da nam an toan tren dia o buoc tren. Tu day tro di neu S3 loi
                                // thi file van con nguyen, chi la nam trong hang doi cho day lai.
                                string objectKeyForThisFile = streamProvider.FileData.Count == 1 ? requestedObjectKey : null;

                                S3StoreResult s3Result = S3StorageService.Store(
                                    clientCode,
                                    i.LocalFileName,
                                    fileStoreLocation,
                                    originalName,
                                    objectKeyForThisFile,
                                    storageMode == StorageMode.S3Only);

                                fui.Url = s3Result.Url;
                            }
                            catch (Exception exs3)
                            {
                                // Giu nguyen duong dan vat ly de client van doc duoc file.
                                LogSystem.Error(exs3);
                            }

                            return fui;
                        }

                        try
                        {
                            string ConnectionString = (ConfigurationManager.AppSettings["fss.Api.MongoDB.ConnectionString"] ?? "").ToString();
                            string DatabaseName = (ConfigurationManager.AppSettings["fss.Api.MongoDB.DatabaseName"] ?? "").ToString();
                            if (!String.IsNullOrEmpty(ConnectionString) && !String.IsNullOrEmpty(DatabaseName) && (storageMode == StorageMode.GridFSOnly || storageMode == StorageMode.Both))
                            {
                                MongoFileService mongoFileService = new MongoFileService(
                                    ConfigurationManager.AppSettings["fss.Api.MongoDB.ConnectionString"],
                                    ConfigurationManager.AppSettings["fss.Api.MongoDB.DatabaseName"],
                                    path,
                                    storageMode
                                );

                                using (var fileStream = new FileStream(i.LocalFileName, FileMode.Open, FileAccess.Read))
                                {
                                    var fileMongoTask = mongoFileService.UploadFileAsync(fileStream, originalName, fileStream.Length);

                                    fui.Url = storageMode == StorageMode.GridFSOnly ? fileMongoTask.ToString() : fui.Url;
                                }

                                if (storageMode == StorageMode.GridFSOnly)
                                {
                                    string destinationPath = Path.Combine(path, info.Name);
                                    if (System.IO.File.Exists(destinationPath))
                                    {
                                        System.IO.File.Delete(destinationPath);
                                    }
                                }
                            }
                        }
                        catch (Exception exx)
                        {
                            LogSystem.Error(exx);
                        }

                        return fui;
                    }).ToList(); // Chay ngay: Select luoi se day S3 lai moi lan danh sach bi duyet.

                    return (IEnumerable<FileUploadInfo>)fileInfo;
                });
                return task;
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
            return null;
        }

        /// <summary>
        /// Tải file bằng phương thức GET, trả về dữ liệu nhị phân trực tiếp.
        /// Khác với Download ở chỗ không mã hoá base64 và không nạp cả file vào bộ nhớ,
        /// nên dán được vào trình duyệt, dùng được trong thẻ img/iframe/embed.
        /// </summary>
        /// <param name="id">
        /// Giá trị Url mà API Upload trả về. Chấp nhận cả hai dạng:
        /// đường dẫn vật lý (chứa \Upload) hoặc chuỗi ObjectId của GridFS.
        /// </param>
        [HttpGet]
        [ActionName("Get")]
        public HttpResponseMessage Get(string id = null)
        {
            if (String.IsNullOrWhiteSpace(id))
            {
                return Request.CreateErrorResponse(HttpStatusCode.BadRequest, "Thieu tham so id.");
            }

            try
            {
                string normalized = id.Replace("/", "\\");

                // File vat ly: giu nguyen hanh vi cu, doc thang tu o dia.
                if (normalized.Contains("\\" + Constant.UPLOAD_FOLDER))
                {
                    string physicalPath = HttpContext.Current.Server.MapPath(String.Format("~{0}", normalized));
                    if (!System.IO.File.Exists(physicalPath))
                    {
                        return Request.CreateErrorResponse(HttpStatusCode.NotFound, "Khong tim thay file tren o dia.");
                    }

                    var diskStream = new FileStream(physicalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    return BuildFileResponse(diskStream, Path.GetFileName(physicalPath), diskStream.Length);
                }

                // GridFS: id phai la chuoi hex 24 ky tu.
                ObjectId objectId;
                if (!ObjectId.TryParse(id.Trim(), out objectId))
                {
                    return Request.CreateErrorResponse(HttpStatusCode.BadRequest,
                        "Tham so id khong hop le. Phai la duong dan chua \\Upload hoac chuoi ObjectId 24 ky tu hex.");
                }

                StorageMode storageMode = (StorageMode)Convert.ToInt32(ConfigurationManager.AppSettings["fss.Api.StorageMode"] ?? "0");
                MongoFileService mongoFileService = new MongoFileService(
                    ConfigurationManager.AppSettings["fss.Api.MongoDB.ConnectionString"],
                    ConfigurationManager.AppSettings["fss.Api.MongoDB.DatabaseName"],
                    null,
                    storageMode);

                // Chi bat seekable khi client thuc su yeu cau Range, de tranh mot luot truy van thua.
                bool needRange = Request.Headers.Range != null;
                var gridFsStream = mongoFileService.OpenDownloadStream(objectId, needRange);
                if (gridFsStream == null)
                {
                    return Request.CreateErrorResponse(HttpStatusCode.NotFound, "Khong tim thay file trong MongoDB.");
                }

                return BuildFileResponse(gridFsStream, gridFsStream.FileInfo.Filename, gridFsStream.FileInfo.Length);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, "Loi khi tai file.");
            }
        }

        /// <summary>
        /// Dựng HttpResponseMessage trả file nhị phân, có xử lý HTTP Range khi client yêu cầu.
        /// Stream được giao cho response quản lý và tự dispose sau khi gửi xong.
        /// </summary>
        private HttpResponseMessage BuildFileResponse(Stream stream, string fileName, long length)
        {
            string mediaType = String.IsNullOrWhiteSpace(fileName)
                ? "application/octet-stream"
                : System.Web.MimeMapping.GetMimeMapping(fileName);

            var response = new HttpResponseMessage();

            if (Request.Headers.Range != null && stream.CanSeek)
            {
                try
                {
                    response.StatusCode = HttpStatusCode.PartialContent;
                    response.Content = new ByteRangeStreamContent(
                        stream, Request.Headers.Range, new MediaTypeHeaderValue(mediaType));
                }
                catch (InvalidByteRangeException ex)
                {
                    stream.Dispose();
                    return Request.CreateErrorResponse(ex);
                }
            }
            else
            {
                response.StatusCode = HttpStatusCode.OK;
                response.Content = new StreamContent(stream);
                response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
                if (length > 0)
                {
                    response.Content.Headers.ContentLength = length;
                }
            }

            // inline de trinh duyet hien thi truc tiep thay vi hoi tai ve.
            var disposition = new ContentDispositionHeaderValue("inline");
            if (!String.IsNullOrWhiteSpace(fileName))
            {
                disposition.FileName = fileName;
            }
            response.Content.Headers.ContentDisposition = disposition;
            response.Headers.AcceptRanges.Add("bytes");

            return response;
        }

        [HttpPost]
        [ActionName("Download")]
        public async Task<ApiResult> Download(ApiParam<string> param)
        {
            byte[] resultFile = null;

            if (param == null || string.IsNullOrEmpty(param.ApiData))
            {
                throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid file parameter."));
            }

            StorageMode storageMode = StorageModeUtil.GetConfiguredMode();

            try
            {
                // File luu tren S3. ResolveStream tu dong uu tien ban tam tren dia khi file chua len duoc S3,
                // nho vay nguoi dung van xem duoc tai lieu trong luc hang doi chua chay xong.
                if (S3KeyBuilder.IsS3Url(param.ApiData))
                {
                    string objectKey = S3KeyBuilder.FromUrl(param.ApiData);
                    if (objectKey == null)
                    {
                        throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.BadRequest, "Invalid S3 object key."));
                    }

                    string s3ContentType;
                    MemoryStream s3Stream = S3StorageService.ResolveStream(objectKey, out s3ContentType);
                    if (s3Stream == null)
                    {
                        throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.NotFound, "File not found on S3."));
                    }

                    using (s3Stream)
                    {
                        resultFile = s3Stream.ToArray();
                    }

                    return new ApiResult(resultFile, this.ActionContext);
                }

                if (param.ApiData.Replace("/", "\\").Contains("\\Upload\\"))
                {
                    string destinationPath = HttpContext.Current.Server.MapPath($"~{param.ApiData.Replace("/", "\\")}");
                    if (System.IO.File.Exists(destinationPath))
                    {
                        using (var fileStream = new FileStream(destinationPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            var memoryStream = new MemoryStream();
                            await fileStream.CopyToAsync(memoryStream);
                            memoryStream.Position = 0;
                            resultFile = memoryStream.ToArray();
                        }
                    }
                    else
                    {
                        throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.NotFound, "File not found on the server."));
                    }
                }
                else
                {
                    MongoFileService mongoFileService = new MongoFileService(
                        ConfigurationManager.AppSettings["fss.Api.MongoDB.ConnectionString"],
                        ConfigurationManager.AppSettings["fss.Api.MongoDB.DatabaseName"],
                        param.ApiData,
                        storageMode
                    );

                    MemoryStream stream = await mongoFileService.DownloadFileAsync(new ObjectId(param.ApiData), this.commonParam);
                    if (stream == null)
                    {
                        throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.NotFound, "File not found in MongoDB."));
                    }

                    if (stream.CanSeek)
                    {
                        stream.Position = 0;
                    }
                    resultFile = stream.ToArray();
                }
            }
            catch (IOException ex)
            {
                LogSystem.Error(ex);
                throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.InternalServerError, "Error accessing the file."));
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.InternalServerError, "An unexpected error occurred."));
            }

            return new ApiResult(resultFile, this.ActionContext);
        }

        [HttpPost]
        [ActionName("Delete")]
        public async Task<ApiResult> Delete(ApiParam<string> param)
        {
            try
            {
                bool resultData = false;
                string clientCode = Request.Headers.GetValues(FssConstant.HEADER_CLIENT_CODE).FirstOrDefault();

                if (!FSS.API.Utility.Util.IsAllowedClientCode(clientCode))
                {
                    throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.Forbidden, "Client code is not allowed"));
                }
                string hstorageMode = Request.Headers.Contains(FssConstant.HEADER_STORAGE_MODE) && Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE) != null ? Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE).FirstOrDefault() : null;

                StorageMode storageMode = StorageModeUtil.GetRequestMode(hstorageMode, clientCode);
                Inventec.Core.ApiResultObject<bool> result = new ApiResultObject<bool>(false, false);

                // File luu tren S3: xoa object tren S3, dong thoi don ban tam va muc hang doi neu con.
                if (param != null && S3KeyBuilder.IsS3Url(param.ApiData))
                {
                    if (this.commonParam == null)
                    {
                        this.commonParam = new CommonParam();
                }

                    string objectKey = S3KeyBuilder.FromUrl(param.ApiData);
                    bool deletedOnS3 = objectKey != null && S3StorageService.Delete(objectKey);
                    if (!deletedOnS3)
                    {
                        this.commonParam.Messages.Add("Xoa file tren S3 that bai");
                    }
                    return new ApiResult(PackResult<bool>(deletedOnS3), this.ActionContext);
                }
                if (param != null)
                {
                    if (this.commonParam == null)
                    {
                        this.commonParam = new CommonParam();
                    }
                    if (!String.IsNullOrEmpty(param.ApiData) && param.ApiData.Replace("/", "\\").Contains("\\Upload"))
                    {
                        string path = HttpContext.Current.Server.MapPath(string.Format("~{0}", param.ApiData.Replace("/", "\\")));
                        if (System.IO.File.Exists(path))
                        {
                            System.IO.File.Delete(path);
                            resultData = true;
                        }
                        else
                        {
                            this.commonParam.Messages.Add("File url is not found");
                        }
                    }
                    else
                    {
                        MongoFileService mongoFileService = new MongoFileService(
                            ConfigurationManager.AppSettings["fss.Api.MongoDB.ConnectionString"],
                            ConfigurationManager.AppSettings["fss.Api.MongoDB.DatabaseName"],
                            param.ApiData,
                            storageMode
                        );
                        Inventec.Common.Logging.LogSystem.Error(Inventec.Common.Logging.LogUtil.TraceData("__FileDelete param.ApiData__", param.ApiData));
                        ObjectId objectId = new ObjectId(param.ApiData);
                        await mongoFileService.DeleteFileAsync(objectId, this.commonParam);
                        resultData = true;
                    }

                    result = PackResult<bool>(resultData);
                }
                return new ApiResult(result, this.ActionContext);
            }
            catch (Exception ex)
            {
                Inventec.Common.Logging.LogSystem.Error(ex);
                return null;
            }
        }

        [HttpPost]
        [ActionName("Scan")]
        public async Task<ApiResult> Scan(ApiParam<string> param)
        {
            try
            {
                List<FileUploadInfo> resultData = null;
                Inventec.Core.ApiResultObject<List<FileUploadInfo>> result = new ApiResultObject<List<FileUploadInfo>>(null, false);

                string clientCode = Request.Headers.GetValues(FssConstant.HEADER_CLIENT_CODE).FirstOrDefault();

                if (!FSS.API.Utility.Util.IsAllowedClientCodeScan(clientCode))
                {
                    throw new HttpResponseException(Request.CreateResponse(HttpStatusCode.Forbidden, "Client code is not allowed"));
                }
                string hstorageMode = Request.Headers.Contains(FssConstant.HEADER_STORAGE_MODE) && Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE) != null ? Request.Headers.GetValues(FssConstant.HEADER_STORAGE_MODE).FirstOrDefault() : null;

                StorageMode storageMode = StorageModeUtil.GetRequestMode(hstorageMode, clientCode);

                if (param != null)
                {
                    if (this.commonParam == null)
                    {
                        this.commonParam = new CommonParam();
                    }

                    // Che do S3Only da xoa ban tren dia sau khi day len S3 nen quet thu muc se khong thay
                    // nhung file da chuyen di. Van quet phan con lai (file cu chua chuyen, file dang cho
                    // trong hang doi) va bao cho ben goi biet ket qua chi la mot phan, con hon la nem loi
                    // roi tra ve null nhu truoc - luc do ben goi khong phan biet duoc "khong co file"
                    // voi "FSS khong quet duoc".
                    if (storageMode == StorageMode.S3Only)
                    {
                        this.commonParam.Messages.Add("Che do luu tru hien tai la S3Only: ket qua quet chi gom cac file con tren dia, khong gom cac file da chuyen len S3.");
                    }

                    switch (storageMode)
                    {
                        case StorageMode.Both: // Xử lý khi lưu trữ cả hai
                        case StorageMode.PhysicalAndS3: // Lưu cả ổ cứng và S3: bản trên đĩa vẫn còn nên quét như lưu vật lý
                        case StorageMode.S3Only: // Chỉ lưu S3: chỉ còn quét được phần chưa chuyển đi
                        case StorageMode.PhysicalOnly:// Xử lý khi chỉ lưu trữ vật lý
                            if (!String.IsNullOrWhiteSpace(Constant.VIRTUAL_DIRECTORY_SCAN))
                            {
                                string[] virtualDirectoryScan = Constant.VIRTUAL_DIRECTORY_SCAN.Split('|');
                                foreach (string virDir in virtualDirectoryScan)
                                {
                                    if (!String.IsNullOrEmpty(virDir))
                                    {
                                        string virDirectoryPath = HttpContext.Current.Server.MapPath(string.Format("\\{0}\\{1}", virDir, clientCode));
                                        if (Directory.Exists(virDirectoryPath))
                                        {
                                            //chỉ lấy folder theo param.ApiData
                                            foreach (var folder in FolderHelper.Search(string.Format($"{virDir}_{clientCode}.txt"), param.ApiData))
                                            {
                                                foreach (var file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
                                                {
                                                    if (resultData == null)
                                                    {
                                                        resultData = new List<FileUploadInfo>();
                                                    }
                                                    //Inventec.Common.Logging.LogSystem.Info("virDirectoryPath folder file: " + file);
                                                    FileUploadInfo fui = new FileUploadInfo();
                                                    fui.OriginalName = Path.GetFileNameWithoutExtension(file);
                                                    fui.Url = string.Format("\\{0}\\{1}{2}", virDir, clientCode, file.Replace(virDirectoryPath, ""));
                                                    ((List<FileUploadInfo>)resultData).Add(fui);
                                                }
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                            break;
                        case StorageMode.GridFSOnly: // Chỉ lưu GridFS: không có thư mục nào để quét
                        default:
                            // Truoc day nem ArgumentOutOfRangeException roi bi catch o duoi nuot mat,
                            // ben goi nhan ve null va khong biet vi sao. Nay tra ve ket qua rong kem
                            // thong bao ro rang.
                            LogSystem.Info("Scan khong ap dung cho che do luu tru " + storageMode + " (client " + clientCode + ").");
                            this.commonParam.Messages.Add("Che do luu tru " + storageMode + " khong ho tro quet thu muc.");
                            break;
                    }
                }

                result = PackResult<List<FileUploadInfo>>(resultData);

                return new ApiResult(result, this.ActionContext);
            }
            catch (Exception ex)
            {
                Inventec.Common.Logging.LogSystem.Error(ex);
            }
            return null;
        }
    }
}
