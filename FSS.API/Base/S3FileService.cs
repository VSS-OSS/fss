using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FSS.API.Utility;
using Inventec.Common.Logging;
using System;
using System.Configuration;
using System.IO;
using System.Net;
using System.Security.Cryptography;

namespace FSS.API.Base
{
    /// <summary>Ket qua mot lan day file len S3.</summary>
    public class S3PutResult
    {
        public bool Success;
        public string ObjectKey;
        public string Md5Base64;
        public string Md5Hex;
        public string Sha256Hex;
        public long Length;
        public string ETag;
        public string ErrorMessage;
    }

    /// <summary>
    /// Lop giao tiep S3 cua FSS. Dung cho ca AWS S3 that lan cac ban S3-compatible (MinIO, Ceph).
    /// Nguyen tac:
    /// - Khong bao gio ghi access key/secret key ra log.
    /// - Moi lan ghi deu kem Content-MD5 de S3 tu kiem tra toan ven, va doi chieu lai ETag sau khi ghi.
    /// - Khong dat ACL public cho bat ky object nao.
    /// </summary>
    public class S3FileService
    {
        private static readonly object _clientLock = new object();
        private static AmazonS3Client _client;

        /// <summary>Cho phep dung endpoint http (chi de thu nghiem noi bo). Mac dinh bat buoc https.</summary>
        private static readonly bool ALLOW_INSECURE =
            "true".Equals((ConfigurationManager.AppSettings["fss.s3.allowInsecure"] ?? "false").Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Tat chunk-encoding giup tuong thich hon voi cac ban S3-compatible va reverse proxy.</summary>
        private static readonly bool USE_CHUNK_ENCODING =
            "true".Equals((ConfigurationManager.AppSettings["fss.s3.useChunkEncoding"] ?? "false").Trim(), StringComparison.OrdinalIgnoreCase);

        static S3FileService()
        {
            try
            {
                // .NET 4.5 mac dinh chua bat TLS 1.2 - bat buoc phai bat de bat tay duoc voi S3.
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, S3Setting.MAX_CONNECTIONS);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
        }

        /// <summary>Kiem tra cau hinh truoc khi dung. Nem loi neu thieu hoac endpoint khong phai https.</summary>
        public static void EnsureConfigured()
        {
            if (!S3Setting.IsConfigured())
            {
                throw new InvalidOperationException("Cau hinh S3 chua day du (thieu bucket hoac thong tin xac thuc). " + S3Setting.DescribeForLog());
            }

            string serviceUrl = S3Setting.SERVICE_URL;
            if (!String.IsNullOrWhiteSpace(serviceUrl)
                && !serviceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !ALLOW_INSECURE)
            {
                throw new InvalidOperationException("Endpoint S3 phai dung https. Dat fss.s3.allowInsecure=true neu that su can thu nghiem qua http.");
            }
        }

        /// <summary>Client dung chung cho ca AppDomain. AmazonS3Client an toan khi dung tu nhieu luong.</summary>
        public static AmazonS3Client GetClient()
        {
            if (_client != null)
            {
                return _client;
            }

            lock (_clientLock)
            {
                if (_client == null)
                {
                    EnsureConfigured();

                    AmazonS3Config config = new AmazonS3Config();
                    config.ForcePathStyle = S3Setting.FORCE_PATH_STYLE;
                    config.Timeout = TimeSpan.FromSeconds(S3Setting.TIMEOUT_SECONDS);
                    config.MaxErrorRetry = S3Setting.MAX_ERROR_RETRY;

                    if (String.IsNullOrWhiteSpace(S3Setting.SERVICE_URL))
                    {
                        config.RegionEndpoint = RegionEndpoint.GetBySystemName(S3Setting.REGION);
                    }
                    else
                    {
                        config.ServiceURL = S3Setting.SERVICE_URL;
                        config.AuthenticationRegion = S3Setting.REGION;
                    }

                    BasicAWSCredentials credentials = new BasicAWSCredentials(S3Setting.GetAccessKey(), S3Setting.GetSecretKey());
                    _client = new AmazonS3Client(credentials, config);

                    LogSystem.Info("Khoi tao S3 client. " + S3Setting.DescribeForLog());
                }
            }

            return _client;
        }

        /// <summary>
        /// Day mot file tu dia len S3 va doi chieu toan ven.
        /// Khong nem exception: moi loi deu tra ve trong S3PutResult de ben goi quyet dinh giu file lai hay khong.
        /// </summary>
        public static S3PutResult PutFile(string objectKey, string localFilePath, string contentType, string originalName)
        {
            S3PutResult result = new S3PutResult();
            result.ObjectKey = objectKey;

            try
            {
                FileInfo info = new FileInfo(localFilePath);
                if (!info.Exists)
                {
                    result.ErrorMessage = "Khong tim thay file nguon tren dia: " + localFilePath;
                    return result;
                }
                result.Length = info.Length;

                ComputeHashes(localFilePath, result);

                PutObjectRequest request = new PutObjectRequest();
                request.BucketName = S3Setting.BUCKET;
                request.Key = objectKey;
                request.FilePath = localFilePath;
                request.MD5Digest = result.Md5Base64;
                request.UseChunkEncoding = USE_CHUNK_ENCODING;

                if (!String.IsNullOrWhiteSpace(contentType))
                {
                    request.ContentType = contentType;
                }

                // Metadata phuc vu doi soat ve sau. Khong dua thong tin benh nhan vao day.
                request.Metadata.Add("sha256", result.Sha256Hex);
                if (!String.IsNullOrWhiteSpace(originalName))
                {
                    request.Metadata.Add("original-name", SafeMetadataValue(originalName));
                }

                ApplyEncryption(request);

                PutObjectResponse response = GetClient().PutObject(request);
                result.ETag = response.ETag == null ? "" : response.ETag.Trim(QUOTE);

                // Voi mot lan PUT don (khong multipart), ETag chinh la MD5 dang hex.
                if (!String.IsNullOrEmpty(result.ETag)
                    && !result.ETag.Contains("-")
                    && !result.ETag.Equals(result.Md5Hex, StringComparison.OrdinalIgnoreCase))
                {
                    result.ErrorMessage = String.Format("ETag khong khop MD5 sau khi ghi. key={0}; etag={1}", objectKey, result.ETag);
                    return result;
                }

                result.Success = true;
                return result;
            }
            catch (AmazonS3Exception ex)
            {
                result.ErrorMessage = String.Format("Loi S3 khi ghi key={0}: {1} ({2})", objectKey, ex.Message, ex.ErrorCode);
                LogSystem.Error(result.ErrorMessage);
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = String.Format("Loi khi ghi key={0}: {1}", objectKey, ex.Message);
                LogSystem.Error(result.ErrorMessage);
                return result;
            }
        }

        /// <summary>Tai mot object ve bo nho. Tra ve null neu object khong ton tai.</summary>
        public static MemoryStream GetFile(string objectKey, out string contentType)
        {
            contentType = null;
            try
            {
                GetObjectRequest request = new GetObjectRequest();
                request.BucketName = S3Setting.BUCKET;
                request.Key = objectKey;

                using (GetObjectResponse response = GetClient().GetObject(request))
                {
                    contentType = response.Headers.ContentType;
                    MemoryStream memoryStream = new MemoryStream();
                    response.ResponseStream.CopyTo(memoryStream);
                    memoryStream.Position = 0;
                    return memoryStream;
                }
            }
            catch (AmazonS3Exception ex)
            {
                if (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
                LogSystem.Error(String.Format("Loi S3 khi doc key={0}: {1} ({2})", objectKey, ex.Message, ex.ErrorCode));
                throw;
            }
        }

        /// <summary>Kiem tra object da ton tai chua. Tra ve -1 neu chua ton tai, nguoc lai tra ve kich thuoc.</summary>
        public static long GetLength(string objectKey)
        {
            try
            {
                GetObjectMetadataRequest request = new GetObjectMetadataRequest();
                request.BucketName = S3Setting.BUCKET;
                request.Key = objectKey;

                GetObjectMetadataResponse response = GetClient().GetObjectMetadata(request);
                return response.ContentLength;
            }
            catch (AmazonS3Exception ex)
            {
                if (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    return -1;
                }
                throw;
            }
        }

        /// <summary>Xoa mot object. Tra ve false neu that bai.</summary>
        public static bool DeleteFile(string objectKey)
        {
            try
            {
                DeleteObjectRequest request = new DeleteObjectRequest();
                request.BucketName = S3Setting.BUCKET;
                request.Key = objectKey;
                GetClient().DeleteObject(request);
                return true;
            }
            catch (Exception ex)
            {
                LogSystem.Error(String.Format("Loi khi xoa key={0}: {1}", objectKey, ex.Message));
                return false;
            }
        }

        /// <summary>Tinh MD5 (cho Content-MD5) va SHA-256 (de doi soat lau dai) trong mot lan doc file.</summary>
        public static void ComputeHashes(string localFilePath, S3PutResult result)
        {
            using (FileStream stream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (MD5 md5 = MD5.Create())
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    md5.TransformBlock(buffer, 0, read, null, 0);
                    sha256.TransformBlock(buffer, 0, read, null, 0);
                }
                md5.TransformFinalBlock(new byte[0], 0, 0);
                sha256.TransformFinalBlock(new byte[0], 0, 0);

                result.Md5Base64 = Convert.ToBase64String(md5.Hash);
                result.Md5Hex = ToHex(md5.Hash);
                result.Sha256Hex = ToHex(sha256.Hash);
            }
        }

        private static void ApplyEncryption(PutObjectRequest request)
        {
            if (String.IsNullOrWhiteSpace(S3Setting.SSE))
            {
                return;
            }

            if ("aws:kms".Equals(S3Setting.SSE, StringComparison.OrdinalIgnoreCase))
            {
                request.ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS;
                if (!String.IsNullOrWhiteSpace(S3Setting.SSE_KMS_KEY_ID))
                {
                    request.ServerSideEncryptionKeyManagementServiceKeyId = S3Setting.SSE_KMS_KEY_ID;
                }
            }
            else
            {
                request.ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256;
            }
        }

        /// <summary>Metadata cua S3 chi nhan ky tu ASCII in duoc.</summary>
        private static string SafeMetadataValue(string value)
        {
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] < 32 || chars[i] > 126)
                {
                    chars[i] = '_';
                }
            }
            return new string(chars);
        }

        private const char QUOTE = '"';

        private static string ToHex(byte[] bytes)
        {
            char[] chars = new char[bytes.Length * 2];
            const string digits = "0123456789abcdef";
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = digits[bytes[i] >> 4];
                chars[i * 2 + 1] = digits[bytes[i] & 0x0F];
            }
            return new string(chars);
        }
    }
}
