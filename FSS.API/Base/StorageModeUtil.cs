using Inventec.Common.Logging;
using System;
using System.Configuration;

namespace FSS.API.Base
{
    /// <summary>
    /// Doc va dien giai che do luu tru.
    /// Truoc day moi noi trong FileController tu Convert.ToInt32 roi ep kieu, gap gia tri la thi nem exception.
    /// Gom lai mot cho de them che do S3 khong lam vo cac che do cu.
    ///
    /// AI CHOT CHE DO LUU TRU:
    /// FSS la ben so huu kho, nen FSS chot. Thu tu uu tien khi quyet dinh che do cho mot request:
    ///   1. fss.Api.StorageMode.{MA_CLIENT} - FSS chot rieng cho mot backend, vi du fss.Api.StorageMode.EMR
    ///   2. fss.Api.StorageMode              - FSS chot chung cho moi backend
    ///   3. PhysicalOnly                     - khong cau hinh gi thi giu nguyen hanh vi cu
    /// Header fss-StorageMode do client gui CHI duoc dung khi fss.Api.StorageMode.AllowClientOverride = true,
    /// va ke ca luc do van bi gioi han trong danh sach fss.Api.StorageMode.Allowed neu khoa nay co gia tri.
    ///
    /// Vi sao doi: truoc day header cua client luon thang cau hinh cua FSS. Moi backend mang mot ban
    /// fss.StorageMode rieng trong app config cua no, tuc la N nguon su that ma khong nguon nao thuoc ve
    /// ben giu kho. Muon chuyen ca cum sang S3 phai sua va recycle tung backend, sot mot cai la no van
    /// ghi xuong dia. Nay FSS chot, cau hinh cua client tro thanh de nghi chu khong con la menh lenh.
    /// </summary>
    public class StorageModeUtil
    {
        private const string KEY_MODE = "fss.Api.StorageMode";
        private const string KEY_ALLOW_OVERRIDE = "fss.Api.StorageMode.AllowClientOverride";
        private const string KEY_ALLOWED = "fss.Api.StorageMode.Allowed";

        /// <summary>Client co duoc phep dung header fss-StorageMode de doi che do khong. Mac dinh la khong.</summary>
        public static bool AllowClientOverride()
        {
            bool allow;
            string value = ConfigurationManager.AppSettings[KEY_ALLOW_OVERRIDE];
            return bool.TryParse((value ?? "").Trim(), out allow) && allow;
        }

        /// <summary>Che do cau hinh chung trong Web.config (fss.Api.StorageMode). Gia tri khong hop le thi coi nhu PhysicalOnly.</summary>
        public static StorageMode GetConfiguredMode()
        {
            return Parse(ConfigurationManager.AppSettings[KEY_MODE], StorageMode.PhysicalOnly);
        }

        /// <summary>
        /// Che do FSS chot cho mot backend cu the: uu tien khoa rieng fss.Api.StorageMode.{MA_CLIENT},
        /// khong khai bao thi lay khoa chung. Day la che do co hieu luc khi client khong duoc phep tu quyet.
        /// </summary>
        public static StorageMode GetConfiguredMode(string clientCode)
        {
            if (String.IsNullOrWhiteSpace(clientCode))
            {
                return GetConfiguredMode();
            }

            string perClient = ConfigurationManager.AppSettings[KEY_MODE + "." + clientCode.Trim().ToUpperInvariant()];
            return Parse(perClient, GetConfiguredMode());
        }

        /// <summary>
        /// Che do ap dung cho mot request, khong biet client nao goi.
        /// Giu lai de cac loi goi cu khong phai sua; nen dung ban co clientCode.
        /// </summary>
        public static StorageMode GetRequestMode(string headerValue)
        {
            return GetRequestMode(headerValue, null);
        }

        /// <summary>
        /// Che do ap dung cho mot request.
        /// FSS chot theo cau hinh; header cua client chi duoc xet khi AllowClientOverride = true.
        /// </summary>
        public static StorageMode GetRequestMode(string headerValue, string clientCode)
        {
            StorageMode configured = GetConfiguredMode(clientCode);

            if (String.IsNullOrWhiteSpace(headerValue))
            {
                return configured;
            }

            StorageMode requested = Parse(headerValue, configured);
            if (requested == configured)
            {
                return configured;
            }

            if (!AllowClientOverride())
            {
                // Khong nem loi: client cu van gui header nay trong suot giai doan chuyen doi.
                // Chi ghi log de van hanh nhin ra backend nao dang cau hinh lech voi FSS.
                LogSystem.Info(String.Format(
                    "Bo qua header fss-StorageMode={0} cua client {1}: FSS chot che do {2}. Bat fss.Api.StorageMode.AllowClientOverride neu muon cho client tu quyet.",
                    headerValue, clientCode ?? "(khong ro)", configured));
                return configured;
            }

            if (!IsAllowedForClient(requested))
            {
                LogSystem.Info(String.Format(
                    "Bo qua header fss-StorageMode={0} cua client {1}: che do nay khong nam trong danh sach {2}. FSS giu che do {3}.",
                    headerValue, clientCode ?? "(khong ro)", KEY_ALLOWED, configured));
                return configured;
            }

            LogSystem.Info(String.Format("Client {0} doi che do luu tru sang {1} bang header (FSS dang cho phep).",
                clientCode ?? "(khong ro)", requested));
            return requested;
        }

        /// <summary>
        /// Co bat ky duong nao dan file len S3 khong: che do chung, che do rieng cua mot client bat ky,
        /// hoac FSS dang cho client tu quyet (luc do client co the chon che do S3).
        /// Dung de quyet dinh co bat tien trinh day lai S3 hay khong - chi nhin che do chung la thieu
        /// khi chi mot vai backend duoc chot sang S3.
        /// </summary>
        public static bool AnyConfiguredModeUsesS3()
        {
            if (UsesS3(GetConfiguredMode()) || AllowClientOverride())
            {
                return true;
            }

            foreach (string key in ConfigurationManager.AppSettings.AllKeys)
            {
                if (key == null || !key.StartsWith(KEY_MODE + ".", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (key.Equals(KEY_ALLOW_OVERRIDE, StringComparison.OrdinalIgnoreCase)
                    || key.Equals(KEY_ALLOWED, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (UsesS3(Parse(ConfigurationManager.AppSettings[key], StorageMode.PhysicalOnly)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Che do co ghi len S3 khong.</summary>
        public static bool UsesS3(StorageMode mode)
        {
            return mode == StorageMode.S3Only || mode == StorageMode.PhysicalAndS3;
        }

        /// <summary>Che do co ghi vao GridFS khong.</summary>
        public static bool UsesGridFS(StorageMode mode)
        {
            return mode == StorageMode.GridFSOnly || mode == StorageMode.Both;
        }

        /// <summary>Che do co giu lai ban tren dia khong.</summary>
        public static bool KeepsLocalCopy(StorageMode mode)
        {
            return mode == StorageMode.PhysicalOnly || mode == StorageMode.Both || mode == StorageMode.PhysicalAndS3;
        }

        /// <summary>
        /// Che do nay co nam trong danh sach client duoc phep tu chon khong (fss.Api.StorageMode.Allowed).
        /// Khoa de trong thi khong gioi han gi. Khai bao bang so hoac ten, phan cach bang dau gach dung,
        /// vi du "0|4" nghia la client chi duoc chon PhysicalOnly hoac PhysicalAndS3.
        /// Dung danh sach chu khong dung muc tran, vi enum nay khong xep theo thu tu an toan:
        /// PhysicalAndS3 (4) giu ban tren dia nen an toan hon S3Only (3) du so lon hon.
        /// </summary>
        private static bool IsAllowedForClient(StorageMode requested)
        {
            string allowedSetting = ConfigurationManager.AppSettings[KEY_ALLOWED];
            if (String.IsNullOrWhiteSpace(allowedSetting))
            {
                return true;
            }

            foreach (string token in allowedSetting.Split('|'))
            {
                if (String.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                // Parse voi mac dinh la chinh gia tri dang xet se lam moi token rac deu "hop le",
                // nen dung mot gia tri khong the trung lam moc de phan biet token khong doc duoc.
                StorageMode parsed = Parse(token, (StorageMode)(-1));
                if (parsed == requested)
                {
                    return true;
                }
            }

            return false;
        }

        private static StorageMode Parse(string value, StorageMode defaultMode)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                return defaultMode;
            }

            int number;
            if (int.TryParse(value.Trim(), out number) && Enum.IsDefined(typeof(StorageMode), number))
            {
                return (StorageMode)number;
            }

            StorageMode parsed;
            if (Enum.TryParse(value.Trim(), true, out parsed) && Enum.IsDefined(typeof(StorageMode), parsed))
            {
                return parsed;
            }

            return defaultMode;
        }
    }
}
