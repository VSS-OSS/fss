using FSS.API.Utility;
using Inventec.Common.Logging;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Hosting;

namespace FSS.API.Base
{
    /// <summary>Mot muc dang cho day len S3.</summary>
    public class S3SpoolItem
    {
        public string ObjectKey;
        public string LocalFilePath;
        public string OriginalName;
        public string ContentType;
        public string ClientCode;
        public long Length;
        public int Attempts;
        public DateTime CreatedUtc;
        public DateTime LastAttemptUtc;
        public DateTime NextAttemptUtc;
        public string LastError;

        /// <summary>Da vuot so lan thu lai cho phep, can nguoi van hanh vao xu ly.</summary>
        public bool IsExhausted;

        public int PendingMinutes
        {
            get { return (int)(DateTime.UtcNow - CreatedUtc).TotalMinutes; }
        }
    }

    /// <summary>Tong hop tinh trang hang doi, phuc vu endpoint giam sat va canh bao.</summary>
    public class S3SpoolStatus
    {
        public bool Enabled;
        public string Bucket;
        public int PendingCount;
        public int ExhaustedCount;
        public int OldestPendingMinutes;
        public string OldestPendingKey;
        public bool Alert;

        /// <summary>So file da len S3 ma van con giu ban tren dia (che do PhysicalAndS3). -1 neu khong doc duoc so.</summary>
        public int LocalCopyCount;
    }

    /// <summary>
    /// So theo doi cac file da nam an toan tren dia nhung chua len duoc S3.
    /// Ban than file goc KHONG bi di chuyen: no van nam nguyen trong thu muc Upload,
    /// nho vay duong dan vat ly cu van doc duoc va khong co nguy co mat du lieu.
    /// Moi muc cho la mot file JSON dat ten theo bam SHA-1 cua object key, nen tra cuu theo key la O(1).
    /// </summary>
    public class S3SpoolStore
    {
        private static readonly object _writeLock = new object();

        private static readonly string SPOOL_FOLDER_SETTING = ConfigurationManager.AppSettings["fss.s3.spool.folder"];

        /// <summary>Thu muc chua so theo doi. Mac dinh App_Data\S3Spool trong thu muc ung dung.</summary>
        public static string GetSpoolFolder()
        {
            string folder = SPOOL_FOLDER_SETTING;
            if (String.IsNullOrWhiteSpace(folder))
            {
                folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "App_Data\\S3Spool");
            }
            else if (folder.StartsWith("~"))
            {
                folder = HostingEnvironment.MapPath(folder);
            }

            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
            return folder;
        }

        /// <summary>Ghi mot muc vao hang doi cho. Ghi de neu da co muc cung object key.</summary>
        public static void Save(S3SpoolItem item)
        {
            try
            {
                lock (_writeLock)
                {
                    string path = GetItemPath(item.ObjectKey);
                    string temp = path + ".tmp";
                    File.WriteAllText(temp, JsonConvert.SerializeObject(item, Formatting.Indented), Encoding.UTF8);
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    File.Move(temp, path);
                }
            }
            catch (Exception ex)
            {
                // Khong nem tiep: neu khong ghi duoc so theo doi thi file goc van con tren dia,
                // nhung phai ghi log muc Error de van hanh biet hang doi dang khong tin cay.
                LogSystem.Error("Khong ghi duoc so theo doi S3 cho key=" + item.ObjectKey + ": " + ex.Message);
            }
        }

        /// <summary>Tra ve muc dang cho cua mot object key, null neu khong co.</summary>
        public static S3SpoolItem Find(string objectKey)
        {
            try
            {
                string path = GetItemPath(objectKey);
                if (!File.Exists(path))
                {
                    return null;
                }
                return JsonConvert.DeserializeObject<S3SpoolItem>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                LogSystem.Error("Khong doc duoc so theo doi S3 cho key=" + objectKey + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>Xoa muc khoi hang doi (da day len S3 thanh cong hoac da xu ly tay).</summary>
        public static void Remove(string objectKey)
        {
            try
            {
                lock (_writeLock)
                {
                    string path = GetItemPath(objectKey);
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
            }
            catch (Exception ex)
            {
                LogSystem.Error("Khong xoa duoc so theo doi S3 cho key=" + objectKey + ": " + ex.Message);
            }
        }

        /// <summary>Liet ke toan bo hang doi.</summary>
        public static List<S3SpoolItem> List()
        {
            List<S3SpoolItem> items = new List<S3SpoolItem>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(GetSpoolFolder(), "*.json", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        S3SpoolItem item = JsonConvert.DeserializeObject<S3SpoolItem>(File.ReadAllText(path, Encoding.UTF8));
                        if (item != null && !String.IsNullOrWhiteSpace(item.ObjectKey))
                        {
                            items.Add(item);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogSystem.Error("Muc hang doi S3 hong: " + path + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
            return items;
        }

        /// <summary>Tong hop tinh trang hang doi de giam sat va canh bao.</summary>
        public static S3SpoolStatus GetStatus()
        {
            S3SpoolStatus status = new S3SpoolStatus();
            status.Enabled = S3Setting.IsConfigured();
            status.Bucket = S3Setting.BUCKET;

            List<S3SpoolItem> items = List();
            status.PendingCount = items.Count;
            status.ExhaustedCount = items.Count(o => o.IsExhausted);

            S3SpoolItem oldest = items.OrderBy(o => o.CreatedUtc).FirstOrDefault();
            if (oldest != null)
            {
                status.OldestPendingMinutes = oldest.PendingMinutes;
                status.OldestPendingKey = oldest.ObjectKey;
            }

            status.Alert = status.ExhaustedCount > 0
                || status.OldestPendingMinutes >= S3Setting.ALERT_PENDING_MINUTES;

            status.LocalCopyCount = S3LocalCopyStore.Count();

            return status;
        }

        private static string GetItemPath(string objectKey)
        {
            return Path.Combine(GetSpoolFolder(), HashKey(objectKey) + ".json");
        }

        private static string HashKey(string objectKey)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(objectKey));
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    builder.Append(b.ToString("x2"));
                }
                return builder.ToString();
            }
        }
    }
}
