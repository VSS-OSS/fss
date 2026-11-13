using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Inventec.Fss.Utility
{
    public class FssConstant
    {
        public static string BASE_URI = ConfigurationManager.AppSettings["fss.uri.base"];
        public static string UPLOAD_URI = ConfigurationManager.AppSettings["fss.uri.upload"];
        public static string DELETE_URI = (ConfigurationManager.AppSettings["fss.uri.delete"] ?? "api/File/Delete");
        public static string DOWNLOAD_URI = (ConfigurationManager.AppSettings["fss.uri.download"] ?? "api/File/Download");
        public static string SCAN_URI = (ConfigurationManager.AppSettings["fss.uri.scan"] ?? "api/File/Scan");
        /// <summary>
        /// Che do luu tru backend nay de nghi, gui len FSS qua header fss-StorageMode.
        /// Ke tu khi FSS chot che do luu tru, gia tri nay chi la DE NGHI: FSS chi xet den no khi
        /// fss.Api.StorageMode.AllowClientOverride = true trong Web.config cua FSS. Muon doi cho luu
        /// cua mot backend thi sua ben FSS (fss.Api.StorageMode.{MA_CLIENT}), khong sua o day.
        /// </summary>
        public static string STORAGE_MODE = (ConfigurationManager.AppSettings["fss.StorageMode"] ?? "");
        /// <summary>Timeout mac dinh (giay) cho moi loi goi sang FSS khi khong khai bao fss.timeout.</summary>
        public const int DEFAULT_TIME_OUT = 300;

        /// <summary>
        /// Timeout (giay) cho moi loi goi sang FSS.
        /// Truoc day dung int.Parse thang: thieu khoa fss.timeout la nem ngay, ma vi day la static field
        /// initializer nen loi bien thanh TypeInitializationException, lam hong MOI loi goi FSS cua
        /// backend do chu khong rieng cho dung den timeout. Nay thieu khoa, khai gia tri la, hoac khai
        /// so <= 0 (HttpClient.Timeout khong nhan gia tri 0) deu roi ve DEFAULT_TIME_OUT.
        /// </summary>
        public static int TIME_OUT = ParseTimeout(ConfigurationManager.AppSettings["fss.timeout"], DEFAULT_TIME_OUT);

        private static int ParseTimeout(string value, int defaultValue)
        {
            int seconds;
            if (!int.TryParse((value ?? "").Trim(), out seconds) || seconds <= 0)
            {
                return defaultValue;
            }
            return seconds;
        }
        public const string HEADER_CLIENT_CODE = "fss-client-code";
        public const string HEADER_FILE_STORE_LOCATION = "fss-file-store-location";
        public const string HEADER_STORAGE_MODE = "fss-StorageMode";
    }
}
