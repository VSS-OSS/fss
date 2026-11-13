using FSS.API.Utility;
using Inventec.Common.Logging;
using System;
using System.IO;

namespace FSS.API.Base
{
    /// <summary>Ket qua cua mot lan luu file theo che do S3.</summary>
    public class S3StoreResult
    {
        /// <summary>Object key tren S3. Luon co gia tri ke ca khi lan day dau tien that bai.</summary>
        public string ObjectKey;

        /// <summary>Gia tri URL tra ve cho client de luu vao CSDL: \S3\{key}.</summary>
        public string Url;

        /// <summary>File da nam tren S3 hay chua.</summary>
        public bool Uploaded;

        /// <summary>File goc con nam tren dia hay khong. Neu chua len S3 thi bat buoc con.</summary>
        public bool LocalKept;

        public string Sha256Hex;
        public long Length;
        public string ErrorMessage;
    }

    /// <summary>
    /// Dieu phoi viec luu file len S3.
    ///
    /// Hop dong an toan du lieu:
    /// 1. File da duoc ghi xuong dia truoc khi ham nay duoc goi (MultipartFormDataStreamProvider lam viec do).
    /// 2. Neu day len S3 thanh cong va da doi chieu toan ven thi moi duoc xoa ban tren dia.
    /// 3. Neu that bai thi giu nguyen ban tren dia va ghi vao hang doi de day lai; khong bao gio mat file.
    /// 4. Du thanh cong hay that bai, URL tra ve deu la \S3\{key} - dia chi cuoi cung cua file.
    ///    Khi chua len duoc S3, duong dan doc se tu dong roi ve ban tren dia (xem ResolveStream).
    /// 5. Che do PhysicalAndS3 con giu ban tren dia sau khi da len S3. Duong dan cua ban do duoc ghi
    ///    vao S3LocalCopyStore, vi object key va duong dan vat ly khong suy ra duoc tu nhau.
    /// </summary>
    public class S3StorageService
    {
        /// <summary>
        /// Luu mot file dang nam tren dia len S3.
        /// </summary>
        /// <param name="clientCode">Ma client goi FSS.</param>
        /// <param name="localFilePath">Duong dan tuyet doi cua file tren dia.</param>
        /// <param name="fileStoreLocation">Thu muc luu tru do client yeu cau.</param>
        /// <param name="originalName">Ten file goc do client gui len.</param>
        /// <param name="requestedKey">Object key do client chi dinh qua header, co the null.</param>
        /// <param name="deleteLocalOnSuccess">Xoa ban tren dia sau khi len S3 thanh cong hay khong.</param>
        public static S3StoreResult Store(string clientCode, string localFilePath, string fileStoreLocation,
            string originalName, string requestedKey, bool deleteLocalOnSuccess)
        {
            S3StoreResult result = new S3StoreResult();
            result.LocalKept = true;

            string objectKey = S3KeyBuilder.Sanitize(requestedKey);
            if (objectKey == null)
            {
                objectKey = S3KeyBuilder.Build(clientCode, fileStoreLocation, Path.GetFileName(localFilePath), DateTime.Now);
            }

            result.ObjectKey = objectKey;
            result.Url = S3KeyBuilder.ToUrl(objectKey);

            S3PutResult putResult = S3FileService.PutFile(objectKey, localFilePath, GetContentType(localFilePath), originalName);
            result.Sha256Hex = putResult.Sha256Hex;
            result.Length = putResult.Length;

            if (putResult.Success)
            {
                result.Uploaded = true;
                S3SpoolStore.Remove(objectKey);

                if (deleteLocalOnSuccess)
                {
                    result.LocalKept = !TryDeleteLocal(localFilePath);
                }

                RecordLocalCopy(clientCode, objectKey, localFilePath, originalName, putResult, result.LocalKept);

                LogSystem.Info(String.Format("Da day file len S3. key={0}; bytes={1}; sha256={2}", objectKey, putResult.Length, putResult.Sha256Hex));
                return result;
            }

            // That bai: giu file tren dia va dua vao hang doi day lai.
            result.ErrorMessage = putResult.ErrorMessage;
            Enqueue(clientCode, objectKey, localFilePath, originalName, putResult, 1);

            LogSystem.Error(String.Format("Day file len S3 that bai, da giu file tren dia va dua vao hang doi. key={0}; loi={1}",
                objectKey, putResult.ErrorMessage));
            return result;
        }

        /// <summary>Day lai mot muc trong hang doi. Tra ve true neu da len S3 thanh cong.</summary>
        public static bool Retry(S3SpoolItem item, bool deleteLocalOnSuccess)
        {
            if (item == null || String.IsNullOrWhiteSpace(item.ObjectKey))
            {
                return false;
            }

            if (!File.Exists(item.LocalFilePath))
            {
                // File goc khong con - kiem tra xem truoc do da len S3 chua de con go khoi hang doi.
                if (S3FileService.GetLength(item.ObjectKey) >= 0)
                {
                    LogSystem.Info("Muc hang doi da co tren S3, go khoi hang doi. key=" + item.ObjectKey);
                    S3SpoolStore.Remove(item.ObjectKey);
                    S3LocalCopyStore.Remove(item.ObjectKey);
                    return true;
                }

                item.LastError = "Khong tim thay file goc tren dia: " + item.LocalFilePath;
                item.IsExhausted = true;
                item.LastAttemptUtc = DateTime.UtcNow;
                S3SpoolStore.Save(item);
                LogSystem.Error("CANH BAO S3: " + item.LastError + " (key=" + item.ObjectKey + ")");
                return false;
            }

            S3PutResult putResult = S3FileService.PutFile(item.ObjectKey, item.LocalFilePath, GetContentType(item.LocalFilePath), item.OriginalName);
            if (putResult.Success)
            {
                S3SpoolStore.Remove(item.ObjectKey);

                bool localKept = true;
                if (deleteLocalOnSuccess)
                {
                    localKept = !TryDeleteLocal(item.LocalFilePath);
                }

                RecordLocalCopy(item.ClientCode, item.ObjectKey, item.LocalFilePath, item.OriginalName, putResult, localKept);

                LogSystem.Info(String.Format("Day lai thanh cong sau {0} lan. key={1}", item.Attempts + 1, item.ObjectKey));
                return true;
            }

            item.Attempts = item.Attempts + 1;
            item.LastAttemptUtc = DateTime.UtcNow;
            item.LastError = putResult.ErrorMessage;
            item.NextAttemptUtc = DateTime.UtcNow.AddSeconds(GetBackoffSeconds(item.Attempts));

            if (item.Attempts >= S3Setting.RETRY_MAX_ATTEMPTS)
            {
                if (!item.IsExhausted)
                {
                    LogSystem.Error(String.Format("CANH BAO S3: da thu {0} lan van khong day duoc file len S3. key={1}; loi={2}. File van con tren dia: {3}",
                        item.Attempts, item.ObjectKey, item.LastError, item.LocalFilePath));
                }
                item.IsExhausted = true;
            }

            S3SpoolStore.Save(item);
            return false;
        }

        /// <summary>
        /// Doc mot file theo object key. Thu tu tim:
        /// 1. Ban tam tren dia neu file con trong hang doi (chua len S3) - luc do S3 chua co gi de doc.
        /// 2. Ban luu tren dia cua che do PhysicalAndS3 - che do nay uu tien o cung, khong phu thuoc S3.
        /// 3. S3 - dia chi chinh thuc cua file.
        /// 4. Ban tren dia du kich thuoc da lech so - luoi do cuoi cung khi S3 su co.
        /// Tra ve null neu khong tim thay o noi nao.
        /// </summary>
        public static MemoryStream ResolveStream(string objectKey, out string contentType)
        {
            contentType = null;

            S3SpoolItem pending = S3SpoolStore.Find(objectKey);
            if (pending != null && !String.IsNullOrWhiteSpace(pending.LocalFilePath) && File.Exists(pending.LocalFilePath))
            {
                contentType = GetContentType(pending.LocalFilePath);
                LogSystem.Info("Doc file tu ban tam tren dia vi chua len S3. key=" + objectKey);
                return ReadAllToMemory(pending.LocalFilePath);
            }

            // Che do PhysicalAndS3 van giu ban tren dia. Duong dan cua ban do khong suy ra duoc tu
            // object key nen phai tra so ban sao moi tim thay. Con dung ban da day len thi doc luon,
            // khong goi S3: nhanh hon va van xem duoc khi S3 cham hoac mat ket noi.
            string matchingPath = S3LocalCopyStore.FindMatchingPath(objectKey);
            if (matchingPath != null)
            {
                contentType = GetContentType(matchingPath);
                LogSystem.Info("Doc file tu ban luu tren dia (PhysicalAndS3). key=" + objectKey);
                return ReadAllToMemory(matchingPath);
            }

            string localPath = S3LocalCopyStore.FindExistingPath(objectKey);

            MemoryStream fromS3 = null;
            try
            {
                fromS3 = S3FileService.GetFile(objectKey, out contentType);
            }
            catch (Exception exS3)
            {
                // GetFile chi tra null khi object khong ton tai; moi loi khac (mat ket noi, sai khoa,
                // loi 5xx cua bucket) deu nem ra. Do chinh la luc can den ban tren dia nhat.
                if (localPath == null)
                {
                    throw;
                }
                LogSystem.Error("CANH BAO S3: loi khi doc tren S3, se roi ve ban luu tren dia. key="
                    + objectKey + ": " + exS3.Message);
            }

            if (fromS3 != null)
            {
                return fromS3;
            }

            if (localPath != null)
            {
                contentType = GetContentType(localPath);
                LogSystem.Error("CANH BAO S3: khong doc duoc tren S3, da roi ve ban luu tren dia. key=" + objectKey);
                return ReadAllToMemory(localPath);
            }

            return null;
        }

        /// <summary>Xoa mot object tren S3, dong thoi don ban tren dia du no nam trong hang doi hay trong so ban sao.</summary>
        public static bool Delete(string objectKey)
        {
            S3SpoolItem pending = S3SpoolStore.Find(objectKey);
            if (pending != null)
            {
                TryDeleteLocal(pending.LocalFilePath);
                S3SpoolStore.Remove(objectKey);
            }

            bool deletedOnS3 = S3FileService.DeleteFile(objectKey);

            // Che do PhysicalAndS3: ban tren dia khong nam trong hang doi. Khong tra so nay thi
            // moi lan client xoa file se de lai mot file mo coi tren dia, khong bao gio don duoc.
            // Chi don khi da xoa duoc tren S3: S3 loi thi giu ca hai ban de con xoa lai duoc,
            // xoa ban tren dia truoc se lam mat luoi do trong khi object van con nam do.
            S3LocalCopyItem localCopy = S3LocalCopyStore.Find(objectKey);
            if (localCopy != null && deletedOnS3)
            {
                TryDeleteLocal(localCopy.LocalFilePath);
                S3LocalCopyStore.Remove(objectKey);
            }

            return deletedOnS3;
        }

        /// <summary>Gian cach giua cac lan thu lai: tang dan, toi da 30 phut.</summary>
        public static int GetBackoffSeconds(int attempts)
        {
            int baseSeconds = S3Setting.RETRY_INTERVAL_SECONDS > 0 ? S3Setting.RETRY_INTERVAL_SECONDS : 60;
            int factor = attempts < 1 ? 1 : (attempts > 6 ? 64 : (1 << (attempts - 1)));
            long seconds = (long)baseSeconds * factor;
            return (int)Math.Min(seconds, 1800);
        }

        private static void Enqueue(string clientCode, string objectKey, string localFilePath, string originalName, S3PutResult putResult, int attempts)
        {
            S3SpoolItem item = S3SpoolStore.Find(objectKey);
            if (item == null)
            {
                item = new S3SpoolItem();
                item.CreatedUtc = DateTime.UtcNow;
            }

            item.ObjectKey = objectKey;
            item.LocalFilePath = localFilePath;
            item.OriginalName = originalName;
            item.ContentType = GetContentType(localFilePath);
            item.ClientCode = clientCode;
            item.Length = putResult.Length;
            item.Attempts = attempts;
            item.LastAttemptUtc = DateTime.UtcNow;
            item.NextAttemptUtc = DateTime.UtcNow.AddSeconds(GetBackoffSeconds(attempts));
            item.LastError = putResult.ErrorMessage;

            S3SpoolStore.Save(item);
        }

        /// <summary>
        /// Ghi hoac go so ban sao tren dia sau khi file da nam tren S3.
        /// Che do PhysicalAndS3 giu lai ban tren dia, ma duong dan vat ly khong suy ra duoc tu object key,
        /// nen khong ghi so thi ban do thanh file mo coi: khong doc lai duoc, khong xoa duoc.
        /// Che do S3Only da xoa ban tren dia nen go muc cu neu truoc do co.
        /// </summary>
        private static void RecordLocalCopy(string clientCode, string objectKey, string localFilePath,
            string originalName, S3PutResult putResult, bool localKept)
        {
            if (!localKept || String.IsNullOrWhiteSpace(localFilePath) || !File.Exists(localFilePath))
            {
                S3LocalCopyStore.Remove(objectKey);
                return;
            }

            S3LocalCopyItem item = new S3LocalCopyItem();
            item.ObjectKey = objectKey;
            item.LocalFilePath = localFilePath;
            item.OriginalName = originalName;
            item.ClientCode = clientCode;
            item.Length = putResult == null ? 0 : putResult.Length;
            item.Sha256Hex = putResult == null ? null : putResult.Sha256Hex;
            item.CreatedUtc = DateTime.UtcNow;

            S3LocalCopyStore.Save(item);
        }

        /// <summary>Doc tron mot file tren dia vao bo nho. Mo voi FileShare.Read de khong chan luot ghi khac.</summary>
        private static MemoryStream ReadAllToMemory(string localFilePath)
        {
            using (FileStream fileStream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                MemoryStream memoryStream = new MemoryStream();
                fileStream.CopyTo(memoryStream);
                memoryStream.Position = 0;
                return memoryStream;
            }
        }

        private static bool TryDeleteLocal(string localFilePath)
        {
            try
            {
                if (!String.IsNullOrWhiteSpace(localFilePath) && File.Exists(localFilePath))
                {
                    File.Delete(localFilePath);
                }
                return true;
            }
            catch (Exception ex)
            {
                // Khong xoa duoc ban tren dia khong phai loi nghiem trong: file tren S3 da an toan.
                LogSystem.Error("Khong xoa duoc ban tren dia sau khi len S3: " + localFilePath + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>Content type suy ra tu duoi file, dung cho header khi tra file ve trinh duyet.</summary>
        public static string GetContentType(string path)
        {
            string extension = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            switch (extension)
            {
                case ".pdf": return "application/pdf";
                case ".json": return "application/json";
                case ".xml": return "application/xml";
                case ".txt": return "text/plain";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".bmp":
                case ".bitmap": return "image/bmp";
                case ".tif": return "image/tiff";
                case ".doc": return "application/msword";
                case ".docx": return "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
                case ".xls": return "application/vnd.ms-excel";
                case ".xlsx": return "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                case ".zip": return "application/zip";
                case ".mp3": return "audio/mpeg";
                case ".mp4": return "video/mp4";
                default: return "application/octet-stream";
            }
        }
    }
}
