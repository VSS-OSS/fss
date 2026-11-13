using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Web;

namespace FSS.API.Utility
{
    public class Constant
    {
        public static string UPLOAD_FOLDER = ConfigurationManager.AppSettings["fss.folder.upload"];
        public static string[] ALLOWED_EXTENSION = ConfigurationManager.AppSettings["fss.allowed.extension"].Split('|');
        public static string[] ALLOWED_CLIENT_CODE = ConfigurationManager.AppSettings["fss.allowed.client"].Split('|');
        
        public static string ALLOWED_CLIENT_CODE_SCAN = ConfigurationManager.AppSettings["fss.allowed.client.scan"];
        public static string VIRTUAL_DIRECTORY_SCAN = ConfigurationManager.AppSettings["fss.virtual.directory.scan"];

        /// <summary>Header cho phep client chi dinh object key tren S3. Chi co hieu luc khi request chi upload mot file.</summary>
        public const string HEADER_OBJECT_KEY = "fss-object-key";

        #region MongoDB

        /// <summary>Chuỗi kết nối đến MongoDB server.</summary>
        public static string MONGO_CONNECTION_STRING = GetString("fss.Api.MongoDB.ConnectionString", "");

        /// <summary>Tên database dùng để lưu file (GridFS).</summary>
        public static string MONGO_DATABASE_NAME = GetString("fss.Api.MongoDB.DatabaseName", "");

        /// <summary>Tên đăng nhập. Để trống nghĩa là MongoDB không bật xác thực.</summary>
        public static string MONGO_USER_NAME = GetString("fss.Api.MongoDB.UserName", "");

        /// <summary>Mật khẩu tương ứng với MONGO_USER_NAME.</summary>
        public static string MONGO_PASSWORD = GetString("fss.Api.MongoDB.Password", "");

        /// <summary>
        /// Database chứa user (authSource). Để trống thì lấy authSource có sẵn
        /// trong chuỗi kết nối, nếu chuỗi kết nối cũng không có thì dùng admin.
        /// </summary>
        public static string MONGO_AUTH_DATABASE = GetString("fss.Api.MongoDB.AuthDatabase", "");

        /// <summary>Cơ chế xác thực. Để trống là tự thương lượng SCRAM.</summary>
        public static string MONGO_AUTH_MECHANISM = GetString("fss.Api.MongoDB.AuthMechanism", "");

        /// <summary>Tên replica set. Để trống nếu chạy standalone.</summary>
        public static string MONGO_REPLICA_SET_NAME = GetString("fss.Api.MongoDB.ReplicaSetName", "");

        public static bool MONGO_USE_SSL = GetBool("fss.Api.MongoDB.UseSsl", false);
        public static bool MONGO_VERIFY_SSL_CERTIFICATE = GetBool("fss.Api.MongoDB.VerifySslCertificate", true);

        public static int MONGO_CONNECT_TIMEOUT_SECOND = GetInt("fss.Api.MongoDB.ConnectTimeoutSecond", 30);
        public static int MONGO_SERVER_SELECTION_TIMEOUT_SECOND = GetInt("fss.Api.MongoDB.ServerSelectionTimeoutSecond", 30);
        public static int MONGO_SOCKET_TIMEOUT_SECOND = GetInt("fss.Api.MongoDB.SocketTimeoutSecond", 0);
        public static int MONGO_MAX_CONNECTION_POOL_SIZE = GetInt("fss.Api.MongoDB.MaxConnectionPoolSize", 100);

        /// <summary>Bật retryable writes. Để trống thì giữ nguyên giá trị trong chuỗi kết nối.</summary>
        public static string MONGO_RETRY_WRITES = GetString("fss.Api.MongoDB.RetryWrites", "");

        /// <summary>Write concern: majority hoặc một số nguyên. Để trống thì giữ nguyên giá trị trong chuỗi kết nối.</summary>
        public static string MONGO_WRITE_CONCERN = GetString("fss.Api.MongoDB.WriteConcern", "");

        /// <summary>Có bật xác thực MongoDB hay không (dựa vào việc đã khai báo UserName).</summary>
        public static bool MONGO_AUTHEN_ENABLED
        {
            get { return !String.IsNullOrWhiteSpace(MONGO_USER_NAME); }
        }

        #endregion

        #region Helper đọc cấu hình

        private static string GetString(string key, string defaultValue)
        {
            string value = ConfigurationManager.AppSettings[key];
            return String.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();
        }

        private static bool GetBool(string key, bool defaultValue)
        {
            bool value;
            return Boolean.TryParse(GetString(key, ""), out value) ? value : defaultValue;
        }

        private static int GetInt(string key, int defaultValue)
        {
            int value;
            return Int32.TryParse(GetString(key, ""), out value) ? value : defaultValue;
        }

        #endregion
    }
}
