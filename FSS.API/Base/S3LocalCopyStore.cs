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
    /// <summary>Mot file DA nam tren S3 nhung van con ban tren dia (che do PhysicalAndS3).</summary>
    public class S3LocalCopyItem
    {
        public string ObjectKey;
        public string LocalFilePath;
        public string OriginalName;
        public string ClientCode;
        public long Length;
        public string Sha256Hex;
        public DateTime CreatedUtc;
    }

    /// <summary>
    /// So theo doi ban sao tren dia cua cac file da len S3 thanh cong (che do PhysicalAndS3).
    ///
    /// Vi sao can so nay: object key tren S3 va duong dan vat ly tren dia KHONG suy ra duoc tu nhau.
    /// Key sinh theo khuon fss.s3.key.template, co chen ma benh vien va ngay thang, lai bi chuan hoa
    /// mat mat (moi ky tu ngoai [A-Za-z0-9._-] doi thanh dau gach). Client chi luu duy nhat URL
    /// \S3\{key} vao CSDL. Khong co so nay thi ban tren dia thanh file mo coi: khong doc lai duoc khi
    /// S3 su co, khong xoa duoc khi client goi Delete, va cu the tich tu mai.
    ///
    /// Khac voi S3SpoolStore: spool la "chua len S3, con phai day lai"; so nay la "da len S3 roi, van
    /// giu ban tren dia de doi soat". Hai vong doi khac nhau nen tach lam hai so.
    /// Moi muc la mot file JSON dat ten theo bam SHA-1 cua object key, nen tra cuu theo key la O(1).
    /// </summary>
    public class S3LocalCopyStore
    {
        private static readonly object _writeLock = new object();

        private static readonly string FOLDER_SETTING = ConfigurationManager.AppSettings["fss.s3.localCopy.folder"];

        /// <summary>Thu muc chua so theo doi. Mac dinh App_Data\S3LocalCopy trong thu muc ung dung.</summary>
        public static string GetFolder()
        {
            string folder = FOLDER_SETTING;
            if (String.IsNullOrWhiteSpace(folder))
            {
                folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "App_Data\\S3LocalCopy");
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

        /// <summary>Ghi nhan mot ban sao tren dia. Ghi de neu da co muc cung object key.</summary>
        public static void Save(S3LocalCopyItem item)
        {
            if (item == null || String.IsNullOrWhiteSpace(item.ObjectKey))
            {
                return;
            }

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
                // Khong nem tiep: file tren S3 va tren dia deu con nguyen, chi la mat duong lan ve ban tren dia.
                // Van phai ghi log Error de van hanh biet so dang khong day du.
                LogSystem.Error("Khong ghi duoc so ban sao tren dia cho key=" + item.ObjectKey + ": " + ex.Message);
            }
        }

        /// <summary>Tra ve ban sao tren dia cua mot object key, null neu khong co.</summary>
        public static S3LocalCopyItem Find(string objectKey)
        {
            if (String.IsNullOrWhiteSpace(objectKey))
            {
                return null;
            }

            try
            {
                string path = GetItemPath(objectKey);
                if (!File.Exists(path))
                {
                    return null;
                }
                return JsonConvert.DeserializeObject<S3LocalCopyItem>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                LogSystem.Error("Khong doc duoc so ban sao tren dia cho key=" + objectKey + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>Duong dan ban sao tren dia neu file do con ton tai that, nguoc lai tra ve null.</summary>
        public static string FindExistingPath(string objectKey)
        {
            S3LocalCopyItem item = Find(objectKey);
            if (item == null || String.IsNullOrWhiteSpace(item.LocalFilePath) || !File.Exists(item.LocalFilePath))
            {
                return null;
            }
            return item.LocalFilePath;
        }

        /// <summary>
        /// Duong dan ban sao tren dia neu con dung la file da day len S3: con ton tai va kich thuoc
        /// khop voi luc ghi so. Ban tren dia co the bi ghi de sau do (upload giu ten goc cung ten file)
        /// trong khi object tren S3 van la ban cu - luc do tra ve null de doc tu S3.
        /// </summary>
        public static string FindMatchingPath(string objectKey)
        {
            S3LocalCopyItem item = Find(objectKey);
            if (item == null || String.IsNullOrWhiteSpace(item.LocalFilePath))
            {
                return null;
            }

            FileInfo info = new FileInfo(item.LocalFilePath);
            if (!info.Exists)
            {
                return null;
            }

            if (item.Length > 0 && info.Length != item.Length)
            {
                LogSystem.Info(String.Format("Ban tren dia da thay doi kich thuoc ({0} -> {1}), bo qua va doc tu S3. key={2}",
                    item.Length, info.Length, objectKey));
                return null;
            }
            return item.LocalFilePath;
        }

        /// <summary>Go mot muc khoi so (da xoa ban tren dia hoac da chuyen han sang chi luu S3).</summary>
        public static void Remove(string objectKey)
        {
            if (String.IsNullOrWhiteSpace(objectKey))
            {
                return;
            }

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
                LogSystem.Error("Khong xoa duoc so ban sao tren dia cho key=" + objectKey + ": " + ex.Message);
            }
        }

        /// <summary>Liet ke toan bo so. Dung cho giam sat va cho cac dot don dep.</summary>
        public static List<S3LocalCopyItem> List()
        {
            List<S3LocalCopyItem> items = new List<S3LocalCopyItem>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(GetFolder(), "*.json", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        S3LocalCopyItem item = JsonConvert.DeserializeObject<S3LocalCopyItem>(File.ReadAllText(path, Encoding.UTF8));
                        if (item != null && !String.IsNullOrWhiteSpace(item.ObjectKey))
                        {
                            items.Add(item);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogSystem.Error("Muc so ban sao tren dia bi hong: " + path + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
            return items;
        }

        /// <summary>So luong ban sao tren dia dang duoc theo doi. Tra ve -1 neu khong doc duoc so.</summary>
        public static int Count()
        {
            try
            {
                return Directory.EnumerateFiles(GetFolder(), "*.json", SearchOption.TopDirectoryOnly).Count();
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return -1;
            }
        }

        private static string GetItemPath(string objectKey)
        {
            return Path.Combine(GetFolder(), HashKey(objectKey) + ".json");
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
