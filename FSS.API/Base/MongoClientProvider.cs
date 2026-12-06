using System;
using System.Collections.Concurrent;
using System.Configuration;
using System.Linq;
using FSS.API.Utility;
using Inventec.Common.Logging;
using MongoDB.Driver;

namespace FSS.API.Base
{
    public static class MongoClientProvider
    {
        private static readonly ConcurrentDictionary<string, MongoClient> CLIENT_CACHE = new ConcurrentDictionary<string, MongoClient>();

        public static MongoClient GetClient(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                connectionString = Constant.MONGO_CONNECTION_STRING;
            }
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ConfigurationErrorsException("Chưa khai báo fss.Api.MongoDB.ConnectionString trong Web.config.");
            }
            string key = $"{connectionString.Trim()}|{Constant.MONGO_USER_NAME}|{Constant.MONGO_AUTH_DATABASE}|{Constant.MONGO_AUTH_MECHANISM}";
            return CLIENT_CACHE.GetOrAdd(key, delegate
            {
                MongoClientSettings settings = BuildSettings(connectionString);
                LogSystem.Info("Khoi tao MongoClient. " + DescribeSettings(settings));
                return new MongoClient(settings);
            });
        }

        public static MongoClientSettings BuildSettings(string connectionString)
        {
            MongoClientSettings mongoClientSettings;
            try
            {
                mongoClientSettings = MongoClientSettings.FromConnectionString(connectionString);
            }
            catch (ArgumentException ex)
            {
                throw new ConfigurationErrorsException("Chuoi ket noi trong fss.Api.MongoDB.ConnectionString khong hop le. Neu khai bao user/mat khau o cac key fss.Api.MongoDB.UserName va Password thi phai bo tham so authSource khoi chuoi ket noi va khai bao lai o key fss.Api.MongoDB.AuthDatabase. Chi tiet loi tu driver: " + ex.Message, (Exception)ex);
            }
            MongoCredential mongoCredential = BuildCredential(mongoClientSettings);
            if (mongoCredential != null)
            {
                mongoClientSettings.Credential = mongoCredential;
            }
            if (!string.IsNullOrWhiteSpace(Constant.MONGO_REPLICA_SET_NAME))
            {
                mongoClientSettings.ReplicaSetName = Constant.MONGO_REPLICA_SET_NAME;
            }
            if (Constant.MONGO_USE_SSL)
            {
                mongoClientSettings.UseSsl = true;
                mongoClientSettings.VerifySslCertificate = Constant.MONGO_VERIFY_SSL_CERTIFICATE;
            }
            if (Constant.MONGO_CONNECT_TIMEOUT_SECOND > 0)
            {
                mongoClientSettings.ConnectTimeout = TimeSpan.FromSeconds(Constant.MONGO_CONNECT_TIMEOUT_SECOND);
            }
            if (Constant.MONGO_SERVER_SELECTION_TIMEOUT_SECOND > 0)
            {
                mongoClientSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(Constant.MONGO_SERVER_SELECTION_TIMEOUT_SECOND);
            }
            if (Constant.MONGO_SOCKET_TIMEOUT_SECOND > 0)
            {
                mongoClientSettings.SocketTimeout = TimeSpan.FromSeconds(Constant.MONGO_SOCKET_TIMEOUT_SECOND);
            }
            if (Constant.MONGO_MAX_CONNECTION_POOL_SIZE > 0)
            {
                mongoClientSettings.MaxConnectionPoolSize = Constant.MONGO_MAX_CONNECTION_POOL_SIZE;
            }
            if (bool.TryParse(Constant.MONGO_RETRY_WRITES, out var result))
            {
                mongoClientSettings.RetryWrites = result;
            }
            if (!string.IsNullOrWhiteSpace(Constant.MONGO_WRITE_CONCERN))
            {
                mongoClientSettings.WriteConcern = ParseWriteConcern(Constant.MONGO_WRITE_CONCERN);
            }
            mongoClientSettings.ApplicationName = "FSS.API";
            return mongoClientSettings;
        }

        private static MongoCredential BuildCredential(MongoClientSettings settings)
        {
            if (!Constant.MONGO_AUTHEN_ENABLED)
            {
                return null;
            }
            string mONGO_USER_NAME = Constant.MONGO_USER_NAME;
            string mONGO_PASSWORD = Constant.MONGO_PASSWORD;
            string text = Constant.MONGO_AUTH_DATABASE;
            if (string.IsNullOrWhiteSpace(text))
            {
                text = ((settings != null && settings.Credential != null && !string.IsNullOrWhiteSpace(settings.Credential.Source)) ? settings.Credential.Source : "admin");
            }
            switch ((Constant.MONGO_AUTH_MECHANISM ?? "").Trim().ToUpperInvariant())
            {
            case "":
            case "DEFAULT":
            case "SCRAM":
            case "SCRAM-SHA-1":
            case "SCRAM-SHA-256":
                return MongoCredential.CreateCredential(text, mONGO_USER_NAME, mONGO_PASSWORD);
            case "MONGODB-CR":
                return MongoCredential.CreateMongoCRCredential(text, mONGO_USER_NAME, mONGO_PASSWORD);
            case "PLAIN":
                return MongoCredential.CreatePlainCredential("$external", mONGO_USER_NAME, mONGO_PASSWORD);
            case "GSSAPI":
                return string.IsNullOrEmpty(mONGO_PASSWORD) ? MongoCredential.CreateGssapiCredential(mONGO_USER_NAME) : MongoCredential.CreateGssapiCredential(mONGO_USER_NAME, mONGO_PASSWORD);
            case "MONGODB-X509":
                if (!Constant.MONGO_USE_SSL)
                {
                    throw new ConfigurationErrorsException("Co che MONGODB-X509 yeu cau fss.Api.MongoDB.UseSsl phai la true.");
                }
                return MongoCredential.CreateMongoX509Credential(mONGO_USER_NAME);
            default:
                throw new ConfigurationErrorsException($"Gia tri fss.Api.MongoDB.AuthMechanism khong hop le: {Constant.MONGO_AUTH_MECHANISM}. Chi chap nhan: rong, SCRAM-SHA-1, SCRAM-SHA-256, MONGODB-CR, PLAIN, GSSAPI, MONGODB-X509.");
            }
        }

        private static WriteConcern ParseWriteConcern(string value)
        {
            string text = value.Trim();
            if (string.Equals(text, "majority", StringComparison.OrdinalIgnoreCase))
            {
                return WriteConcern.WMajority;
            }
            if (int.TryParse(text, out var result) && result >= 0)
            {
                return new WriteConcern(result);
            }
            throw new ConfigurationErrorsException($"Gia tri fss.Api.MongoDB.WriteConcern khong hop le: {value}. Chi chap nhan majority hoac mot so nguyen.");
        }

        public static string DescribeSettings(MongoClientSettings settings)
        {
            string text = ((settings.Servers == null) ? string.Empty : string.Join(",", settings.Servers.Select((MongoServerAddress s) => s.ToString())));
            return string.Format("Server={0}; Database={1}; Authen={2}; UserName={3}; AuthDatabase={4}; Mechanism={5}; Ssl={6}; ReplicaSet={7}; RetryWrites={8}; WriteConcern={9}", text, Constant.MONGO_DATABASE_NAME, (settings.Credential != null) ? "ON" : "OFF", (settings.Credential != null) ? settings.Credential.Username : "(khong co)", (settings.Credential != null) ? settings.Credential.Source : "(khong co)", string.IsNullOrWhiteSpace(Constant.MONGO_AUTH_MECHANISM) ? "SCRAM (mac dinh)" : Constant.MONGO_AUTH_MECHANISM, settings.UseSsl, string.IsNullOrWhiteSpace(settings.ReplicaSetName) ? "(standalone)" : settings.ReplicaSetName, settings.RetryWrites, settings.WriteConcern);
        }
    }
}
