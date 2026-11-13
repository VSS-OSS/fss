using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web;
using FSS.API.Controllers;
using MongoDB.Bson;
using MongoDB.Driver.GridFS;
using MongoDB.Driver;
using Inventec.Common.Logging;
using System.Runtime.InteropServices.ComTypes;
using Inventec.Core;

namespace FSS.API.Base
{
    public enum StorageMode
    {
        PhysicalOnly = 0,
        GridFSOnly = 1,
        Both = 2,

        /// <summary>Chi luu tren S3: ghi xuong dia lam vung tam, len S3 xong va doi chieu xong thi xoa ban tren dia.</summary>
        S3Only = 3,

        /// <summary>Luu ca tren dia lan tren S3. Dung khi chay song song de doi soat truoc khi chuyen han.</summary>
        PhysicalAndS3 = 4
    }
    public class MongoFileService
    {
        /// <summary>Thông báo trả về cho client khi xác thực MongoDB thất bại.</summary>
        private const string AUTHEN_FAILED_MESSAGE = "Xác thực MongoDB thất bại. Vui lòng kiểm tra lại cấu hình đăng nhập MongoDB.";

        private readonly IMongoDatabase _database;
        private readonly GridFSBucket _gridFS;
        private readonly string _physicalStoragePath;
        private readonly StorageMode _storageMode;

        public MongoFileService(string connectionString, string databaseName, string physicalStoragePath, StorageMode storageMode)
        {
            if (String.IsNullOrWhiteSpace(databaseName))
            {
                databaseName = FSS.API.Utility.Constant.MONGO_DATABASE_NAME;
            }

            // Lay MongoClient dung chung, da ap thong tin xac thuc khai bao trong Web.config.
            var client = MongoClientProvider.GetClient(connectionString);
            _database = client.GetDatabase(databaseName);
            _gridFS = new GridFSBucket(_database);
            _physicalStoragePath = physicalStoragePath;
            _storageMode = storageMode;
        }

        // Upload a file based on the configured storage mode
        public ObjectId? UploadFileAsync(Stream fileStream, string fileName, long fileSize)
        {
            const long MaxFileSizeInBytes = 1L * 1024 * 1024 * 1024; // 1GB

            // Kiểm tra kích thước file
            if (fileSize > MaxFileSizeInBytes)
            {
                throw new InvalidOperationException($"File size exceeds the maximum allowed size of 1GB. File size: {fileSize / (1024 * 1024)} MB.");
            }

            ObjectId? fileId = null;

            //if (_storageMode == StorageMode.PhysicalOnly || _storageMode == StorageMode.Both)
            //{
            //    var destinationPath = Path.Combine(_physicalStoragePath, fileName);
            //    using (var destinationStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write))
            //    {
            //        await fileStream.CopyToAsync(destinationStream);
            //    }
            //    fileStream.Position = 0; // Reset stream position for further use
            //}
            fileStream.Position = 0; // Reset stream position for further use

            try
            {
                fileId = _gridFS.UploadFromStream(fileName, fileStream);
            }
            catch (MongoAuthenticationException ex)
            {
                LogSystem.Error(BuildAuthenErrorMessage("Upload file len MongoDB"), ex);
                throw;
            }

            LogSystem.Info(fileId.HasValue
                ? "_gridFS.UploadFromStream thanh cong. fileId=" + fileId
                : "_gridFS.UploadFromStream that bai.");
            return fileId;
        }

        // Download a file based on the configured storage mode
        public async Task<MemoryStream> DownloadFileAsync(ObjectId? fileId, CommonParam param)
        {
            try
            {
                if (fileId.HasValue)
                {
                    Stream gridFsStream = await _gridFS.OpenDownloadStreamAsync(fileId.Value);
                    var memoryStream = new MemoryStream();
                    await gridFsStream.CopyToAsync(memoryStream);
                    memoryStream.Position = 0; // Reset position for further use
                    return memoryStream;
                }
                else
                {
                    param.Messages.Add("Dữ liệu đầu vào không hợp lệ");
                }
            }
            catch (MongoAuthenticationException ex)
            {
                LogSystem.Error(BuildAuthenErrorMessage("Tai file tu MongoDB"), ex);
                param.Messages.Add(AUTHEN_FAILED_MESSAGE);
            }
            catch (Exception ex)
            {
                LogSystem.Error("Tải file không thành công. " + ex.Message);
                param.Messages.Add("File không tồn tại trong MongoDB");
            }

            return null;
        }

        /// <summary>
        /// Mở stream đọc trực tiếp từ GridFS, không nạp toàn bộ file vào bộ nhớ.
        /// Dùng cho API GET trả file nhị phân. Bên gọi có trách nhiệm dispose stream.
        /// </summary>
        /// <param name="fileId">ObjectId của file trong GridFS.</param>
        /// <param name="seekable">
        /// true để stream hỗ trợ tua, cần cho HTTP Range. Đánh đổi là driver
        /// phải đọc trước thông tin file nên tốn thêm một lượt truy vấn.
        /// </param>
        /// <returns>Stream của file, hoặc null nếu không tìm thấy.</returns>
        public GridFSDownloadStream OpenDownloadStream(ObjectId fileId, bool seekable)
        {
            try
            {
                return _gridFS.OpenDownloadStream(fileId, new GridFSDownloadOptions { Seekable = seekable });
            }
            catch (GridFSFileNotFoundException)
            {
                return null;
            }
            catch (MongoAuthenticationException ex)
            {
                LogSystem.Error(BuildAuthenErrorMessage("Mo stream doc file tu MongoDB"), ex);
                throw;
            }
        }

        //Viết hàm DownloadFileAsync từng phần nếu dung lượng file quá lớn
        public async Task DownloadFileInChunksAsync(ObjectId? fileId, string fileName, string destinationPath, int chunkSize = 1024 * 1024)
        {
            int idem = 0;
            int chunkSizeF = 1024 * 1024; // 1MB
            int coutner = chunkSizeF / idem;

            if (_storageMode == StorageMode.GridFSOnly || _storageMode == StorageMode.Both)
            {
                using (var stream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write))
                {
                    var gridFSStream = await _gridFS.OpenDownloadStreamAsync(fileId.Value);
                    byte[] buffer = new byte[chunkSize];
                    int bytesRead;
                    while ((bytesRead = await gridFSStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        await stream.WriteAsync(buffer, 0, bytesRead);
                    }
                }
            }
        }


        /// <summary>
        /// Dựng thông báo lỗi xác thực có kèm cấu hình đang dùng để tiện dò lỗi.
        /// Không bao giờ ghi mật khẩu ra log.
        /// </summary>
        private static string BuildAuthenErrorMessage(string action)
        {
            return String.Format(
                "{0} that bai do xac thuc MongoDB khong thanh cong. " +
                "Kiem tra fss.Api.MongoDB.UserName / Password / AuthDatabase / AuthMechanism trong Web.config. " +
                "Cau hinh hien tai: UserName={1}; AuthDatabase={2}; Mechanism={3}.",
                action,
                FSS.API.Utility.Constant.MONGO_USER_NAME,
                FSS.API.Utility.Constant.MONGO_AUTH_DATABASE,
                String.IsNullOrWhiteSpace(FSS.API.Utility.Constant.MONGO_AUTH_MECHANISM)
                    ? "SCRAM (mac dinh)"
                    : FSS.API.Utility.Constant.MONGO_AUTH_MECHANISM);
        }

        //Viết hàm xoá file
        public async Task DeleteFileAsync(ObjectId? fileId, CommonParam param)
        {
            if (fileId.HasValue)
            {
                try
                {
                    await _gridFS.DeleteAsync(fileId.Value);
                }
                catch (MongoAuthenticationException ex)
                {
                    LogSystem.Error(BuildAuthenErrorMessage("Xoa file tren MongoDB"), ex);
                    param.Messages.Add(AUTHEN_FAILED_MESSAGE);
                    return;
                }
                catch (Exception ex)
                {
                    LogSystem.Error("Xoá file không thành công. " + ex.Message);
                    param.Messages.Add("File không tồn tại trong MongoDB");
                    return;
                }
            }
        }
    }
}