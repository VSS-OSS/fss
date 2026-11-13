using System;
using System.Configuration;

namespace FSS.API.Utility
{
    /// <summary>
    /// Cau hinh ket noi S3 cua FSS.
    /// - Access key/secret key uu tien doc tu bien moi truong, chi fallback ve appSettings khi bien moi truong rong.
    /// - Moi gia tri doc mot lan luc khoi dong AppDomain. Sua Web.config se recycle app pool nen tu dong co hieu luc.
    /// </summary>
    public class S3Setting
    {
        public const string ENV_ACCESS_KEY = "FSS_S3_ACCESS_KEY";
        public const string ENV_SECRET_KEY = "FSS_S3_SECRET_KEY";

        /// <summary>Ten bien the S3: de trong = AWS S3 that; co gia tri = endpoint S3-compatible (MinIO/Ceph).</summary>
        public static readonly string SERVICE_URL = Get("fss.s3.serviceUrl", "");

        public static readonly string REGION = Get("fss.s3.region", "us-east-1");
        public static readonly string BUCKET = Get("fss.s3.bucket", "");

        /// <summary>MinIO/Ceph gan nhu luon can path-style. AWS that thi de false.</summary>
        public static readonly bool FORCE_PATH_STYLE = GetBool("fss.s3.forcePathStyle", true);

        /// <summary>Ma benh vien chen vao object key. Khong duoc chua ky tu dac biet.</summary>
        public static readonly string HOSPITAL_CODE = Get("fss.s3.hospitalCode", "default");

        /// <summary>
        /// Khuon object key. Token ho tro: {client} {hospital} {yyyy} {MM} {dd} {location} {file}
        /// Mac dinh: emr/{hospital-code}/{yyyy}/{MM}/{dd}/{duong-dan-luu-tru}/{ten-file}
        /// </summary>
        public static readonly string KEY_TEMPLATE = Get("fss.s3.key.template", "{client}/{hospital}/{yyyy}/{MM}/{dd}/{location}/{file}");

        /// <summary>Ma hoa phia server: rong = tat, "AES256" = SSE-S3, "aws:kms" = SSE-KMS.</summary>
        public static readonly string SSE = Get("fss.s3.sse", "");
        public static readonly string SSE_KMS_KEY_ID = Get("fss.s3.sse.kmsKeyId", "");

        public static readonly int TIMEOUT_SECONDS = GetInt("fss.s3.timeoutSeconds", 120);
        public static readonly int MAX_ERROR_RETRY = GetInt("fss.s3.maxErrorRetry", 3);
        public static readonly int MAX_CONNECTIONS = GetInt("fss.s3.maxConnections", 50);

        /// <summary>Chu ky quet hang doi upload lai. &lt;= 0 thi khong bat tien trinh quet.</summary>
        public static readonly int RETRY_INTERVAL_SECONDS = GetInt("fss.s3.retry.intervalSeconds", 60);

        /// <summary>So lan thu lai toi da truoc khi danh dau la loi keo dai va canh bao.</summary>
        public static readonly int RETRY_MAX_ATTEMPTS = GetInt("fss.s3.retry.maxAttempts", 10);

        /// <summary>So phut mot file nam trong hang doi truoc khi coi la loi keo dai va ghi log canh bao.</summary>
        public static readonly int ALERT_PENDING_MINUTES = GetInt("fss.s3.alert.pendingMinutes", 30);

        /// <summary>Lay access key: bien moi truong truoc, appSettings sau.</summary>
        public static string GetAccessKey()
        {
            string value = Environment.GetEnvironmentVariable(ENV_ACCESS_KEY);
            if (String.IsNullOrWhiteSpace(value))
            {
                value = Get("fss.s3.accessKey", "");
            }
            return value == null ? "" : value.Trim();
        }

        /// <summary>Lay secret key: bien moi truong truoc, appSettings sau.</summary>
        public static string GetSecretKey()
        {
            string value = Environment.GetEnvironmentVariable(ENV_SECRET_KEY);
            if (String.IsNullOrWhiteSpace(value))
            {
                value = Get("fss.s3.secretKey", "");
            }
            return value == null ? "" : value.Trim();
        }

        /// <summary>Cau hinh du de goi S3 hay chua. Khong log gia tri key o bat ky dau.</summary>
        public static bool IsConfigured()
        {
            return !String.IsNullOrWhiteSpace(BUCKET)
                && !String.IsNullOrWhiteSpace(GetAccessKey())
                && !String.IsNullOrWhiteSpace(GetSecretKey());
        }

        /// <summary>Mo ta cau hinh dung de ghi log. Tuyet doi khong chua access key/secret key.</summary>
        public static string DescribeForLog()
        {
            return String.Format("bucket={0}; serviceUrl={1}; region={2}; pathStyle={3}; sse={4}; hasAccessKey={5}",
                BUCKET,
                String.IsNullOrWhiteSpace(SERVICE_URL) ? "(aws)" : SERVICE_URL,
                REGION,
                FORCE_PATH_STYLE,
                String.IsNullOrWhiteSpace(SSE) ? "(off)" : SSE,
                !String.IsNullOrWhiteSpace(GetAccessKey()));
        }

        private static string Get(string key, string defaultValue)
        {
            string value = ConfigurationManager.AppSettings[key];
            return String.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();
        }

        private static int GetInt(string key, int defaultValue)
        {
            int result;
            return int.TryParse(Get(key, ""), out result) ? result : defaultValue;
        }

        private static bool GetBool(string key, bool defaultValue)
        {
            bool result;
            return bool.TryParse(Get(key, ""), out result) ? result : defaultValue;
        }
    }
}
