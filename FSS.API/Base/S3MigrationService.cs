using FSS.API.Utility;
using Inventec.Common.Logging;
using System;
using System.IO;
using System.Web.Hosting;

namespace FSS.API.Base
{
    /// <summary>Ket qua chuyen mot file cu tu dia len S3.</summary>
    public class S3MigrateResult
    {
        public bool Success;

        /// <summary>URL vat ly cu, giu nguyen de ben goi doi chieu.</summary>
        public string LegacyUrl;

        /// <summary>URL moi de ghi vao CSDL sau khi doi soat dat.</summary>
        public string Url;

        public string ObjectKey;
        public long Length;
        public string Sha256Hex;

        /// <summary>Da doi chieu lai kich thuoc tren S3 sau khi ghi hay chua.</summary>
        public bool Verified;

        public string ErrorMessage;
    }

    /// <summary>
    /// Chuyen cac file da nam san tren dia (duong dan dang \Upload\...) len S3.
    ///
    /// Nguyen tac an toan cho dot chuyen du lieu cu:
    /// - Chi GHI len S3 va doi chieu, TUYET DOI khong xoa file cu trong cung mot buoc.
    /// - Viec xoa file cu la mot loi goi rieng (PurgeLocal), chi nen chay sau khi ben goi
    ///   da cap nhat URL moi vao CSDL va da doi soat xong.
    /// - Neu object da ton tai tren S3 va dung kich thuoc thi coi nhu da chuyen, khong ghi de.
    /// </summary>
    public class S3MigrationService
    {
        /// <summary>Chuyen mot file cu len S3. Khong xoa file goc.</summary>
        public static S3MigrateResult Migrate(string legacyUrl, string requestedKey)
        {
            S3MigrateResult result = new S3MigrateResult();
            result.LegacyUrl = legacyUrl;

            try
            {
                string localPath = ResolveLocalPath(legacyUrl);
                if (localPath == null)
                {
                    result.ErrorMessage = "Duong dan khong hop le hoac nam ngoai thu muc Upload: " + legacyUrl;
                    return result;
                }

                if (!File.Exists(localPath))
                {
                    result.ErrorMessage = "Khong tim thay file tren dia: " + legacyUrl;
                    return result;
                }

                string objectKey = S3KeyBuilder.Sanitize(requestedKey);
                if (objectKey == null)
                {
                    objectKey = BuildKeyFromLegacyUrl(legacyUrl, localPath);
                }
                result.ObjectKey = objectKey;
                result.Url = S3KeyBuilder.ToUrl(objectKey);

                FileInfo info = new FileInfo(localPath);
                result.Length = info.Length;

                // Da co san tren S3 va dung kich thuoc thi khong ghi lai.
                long existingLength = S3FileService.GetLength(objectKey);
                if (existingLength == info.Length)
                {
                    S3PutResult hashOnly = new S3PutResult();
                    S3FileService.ComputeHashes(localPath, hashOnly);
                    result.Sha256Hex = hashOnly.Sha256Hex;
                    result.Success = true;
                    result.Verified = true;
                    LogSystem.Info("File cu da co san tren S3, bo qua. key=" + objectKey);
                    return result;
                }

                S3PutResult putResult = S3FileService.PutFile(objectKey, localPath,
                    S3StorageService.GetContentType(localPath), Path.GetFileName(localPath));

                result.Sha256Hex = putResult.Sha256Hex;
                if (!putResult.Success)
                {
                    result.ErrorMessage = putResult.ErrorMessage;
                    return result;
                }

                // Doi soat lai bang mot loi goi doc lai metadata.
                long uploadedLength = S3FileService.GetLength(objectKey);
                result.Verified = uploadedLength == info.Length;
                if (!result.Verified)
                {
                    result.ErrorMessage = String.Format("Kich thuoc tren S3 ({0}) khac tren dia ({1}). key={2}",
                        uploadedLength, info.Length, objectKey);
                    return result;
                }

                result.Success = true;
                LogSystem.Info(String.Format("Da chuyen file cu len S3. url={0}; key={1}; bytes={2}; sha256={3}",
                    legacyUrl, objectKey, info.Length, putResult.Sha256Hex));
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                LogSystem.Error(ex);
                return result;
            }
        }

        /// <summary>
        /// Xoa mot file cu tren dia SAU KHI da doi soat.
        /// Ham tu kiem lai object tren S3 truoc khi xoa; khong doi soat duoc thi khong xoa.
        /// </summary>
        public static bool PurgeLocal(string legacyUrl, string objectKey)
        {
            try
            {
                string localPath = ResolveLocalPath(legacyUrl);
                if (localPath == null)
                {
                    LogSystem.Error("Tu choi xoa: duong dan khong hop le " + legacyUrl);
                    return false;
                }

                if (!File.Exists(localPath))
                {
                    // Khong con gi de xoa - coi nhu da xong.
                    return true;
                }

                string key = S3KeyBuilder.Sanitize(objectKey);
                if (key == null)
                {
                    LogSystem.Error("Tu choi xoa: thieu object key hop le cho " + legacyUrl);
                    return false;
                }

                long length = new FileInfo(localPath).Length;
                long onS3 = S3FileService.GetLength(key);
                if (onS3 != length)
                {
                    LogSystem.Error(String.Format("Tu choi xoa file cu vi chua doi soat dat. url={0}; key={1}; dia={2}; s3={3}",
                        legacyUrl, key, length, onS3));
                    return false;
                }

                File.Delete(localPath);
                LogSystem.Info("Da xoa ban cu tren dia sau khi doi soat dat. url=" + legacyUrl);
                return true;
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return false;
            }
        }

        /// <summary>
        /// Doi URL vat ly thanh duong dan tuyet doi, chan moi duong vuot ra ngoai thu muc Upload.
        /// Tra ve null neu khong hop le.
        /// </summary>
        public static string ResolveLocalPath(string legacyUrl)
        {
            if (String.IsNullOrWhiteSpace(legacyUrl))
            {
                return null;
            }

            char back = Convert.ToChar(92);
            string normalized = legacyUrl.Replace('/', back).Trim();
            if (!normalized.StartsWith(back.ToString()))
            {
                return null;
            }

            foreach (string segment in normalized.Split(back))
            {
                if (segment == "..")
                {
                    return null;
                }
            }

            string uploadRoot = HostingEnvironment.MapPath("~" + back + Constant.UPLOAD_FOLDER);
            if (String.IsNullOrEmpty(uploadRoot))
            {
                return null;
            }

            string fullPath = Path.GetFullPath(HostingEnvironment.MapPath("~" + normalized));
            string rootFull = Path.GetFullPath(uploadRoot);

            if (!fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return fullPath;
        }

        /// <summary>
        /// Sinh object key cho file cu: giu nguyen ma client va thu muc luu tru,
        /// phan ngay thang lay theo ngay tao file de file cu nam dung moc thoi gian cua no.
        /// </summary>
        public static string BuildKeyFromLegacyUrl(string legacyUrl, string localPath)
        {
            char back = Convert.ToChar(92);
            string[] parts = legacyUrl.Replace('/', back).Trim(back).Split(back);

            // Dang chuan: Upload \ {clientCode} \ {location...} \ {file}
            string clientCode = parts.Length > 1 ? parts[1] : "unknown";
            string fileName = parts[parts.Length - 1];

            string location = "";
            if (parts.Length > 3)
            {
                location = String.Join("/", parts, 2, parts.Length - 3);
            }

            DateTime createTime = File.GetCreationTime(localPath);
            if (createTime.Year < 2000)
            {
                createTime = File.GetLastWriteTime(localPath);
            }

            return S3KeyBuilder.Build(clientCode, location, fileName, createTime);
        }
    }
}
