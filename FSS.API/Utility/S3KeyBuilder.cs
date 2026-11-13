using System;
using System.Text;
using System.Text.RegularExpressions;

namespace FSS.API.Utility
{
    /// <summary>
    /// Sinh va kiem tra object key tren S3.
    /// Key luon la duong dan tuong doi, dung dau gach cheo xuoi, khong bao gio bat dau bang dau gach cheo.
    /// </summary>
    public class S3KeyBuilder
    {
        private const char BACK_SLASH = '\\';
        private const char SLASH = '/';

        /// <summary>Tien to duong dan ao ma FSS dung de nhan biet mot URL tro toi S3: dang \S3\{key}</summary>
        public static readonly string URL_PREFIX = new string(new char[] { BACK_SLASH, 'S', '3', BACK_SLASH });

        private static readonly Regex INVALID_SEGMENT_CHARS = new Regex(@"[^A-Za-z0-9._\-]", RegexOptions.Compiled);

        /// <summary>
        /// Dung object key tu khuon cau hinh fss.s3.key.template.
        /// </summary>
        /// <param name="clientCode">Ma client goi FSS, vi du EMR.</param>
        /// <param name="fileStoreLocation">Thu muc luu tru client yeu cau, co the null.</param>
        /// <param name="fileName">Ten file vat ly da duoc FSS sinh ra.</param>
        /// <param name="createTime">Thoi diem dung de sinh phan {yyyy}/{MM}/{dd}.</param>
        public static string Build(string clientCode, string fileStoreLocation, string fileName, DateTime createTime)
        {
            string key = S3Setting.KEY_TEMPLATE
                .Replace("{client}", NormalizeSegment(clientCode).ToLowerInvariant())
                .Replace("{hospital}", NormalizeSegment(S3Setting.HOSPITAL_CODE))
                .Replace("{yyyy}", createTime.ToString("yyyy"))
                .Replace("{MM}", createTime.ToString("MM"))
                .Replace("{dd}", createTime.ToString("dd"))
                .Replace("{location}", NormalizePath(fileStoreLocation))
                .Replace("{file}", NormalizeSegment(fileName));

            return Collapse(key);
        }

        /// <summary>
        /// Chuan hoa key do client chi dinh qua header fss-object-key.
        /// Tra ve null neu key khong hop le (rong, vuot thu muc, ky tu dieu khien, qua dai).
        /// </summary>
        public static string Sanitize(string rawKey)
        {
            if (String.IsNullOrWhiteSpace(rawKey))
            {
                return null;
            }

            string key = Collapse(rawKey.Replace(BACK_SLASH, SLASH).Trim());
            if (key.Length == 0 || key.Length > 1024)
            {
                return null;
            }

            foreach (string segment in key.Split(SLASH))
            {
                if (segment.Length == 0 || segment == "." || segment == "..")
                {
                    return null;
                }
            }

            foreach (char c in key)
            {
                if (char.IsControl(c))
                {
                    return null;
                }
            }

            return key;
        }

        /// <summary>Doi object key thanh gia tri URL luu vao CSDL cua client.</summary>
        public static string ToUrl(string objectKey)
        {
            return URL_PREFIX + objectKey.Replace(SLASH, BACK_SLASH);
        }

        /// <summary>Nhan biet mot URL co tro toi S3 hay khong. Chap nhan ca dau gach xuoi lan gach nguoc.</summary>
        public static bool IsS3Url(string url)
        {
            if (String.IsNullOrWhiteSpace(url))
            {
                return false;
            }
            string normalized = url.Replace(SLASH, BACK_SLASH).TrimStart();
            return normalized.StartsWith(URL_PREFIX, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Tach object key tu URL dang \S3\{key}. Tra ve null neu URL khong hop le.</summary>
        public static string FromUrl(string url)
        {
            if (!IsS3Url(url))
            {
                return null;
            }
            string normalized = url.Replace(SLASH, BACK_SLASH).TrimStart();
            return Sanitize(normalized.Substring(URL_PREFIX.Length));
        }

        /// <summary>Bo ky tu khong an toan trong mot doan duong dan.</summary>
        private static string NormalizeSegment(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                return "";
            }
            return INVALID_SEGMENT_CHARS.Replace(value.Trim(), "-");
        }

        /// <summary>Bo ky tu khong an toan nhung giu lai cau truc nhieu cap cua duong dan.</summary>
        private static string NormalizePath(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                return "";
            }

            string[] parts = value.Replace(BACK_SLASH, SLASH).Split(SLASH);
            StringBuilder builder = new StringBuilder();
            foreach (string part in parts)
            {
                string segment = NormalizeSegment(part);
                if (segment.Length == 0 || segment == "." || segment == "..")
                {
                    continue;
                }
                if (builder.Length > 0)
                {
                    builder.Append(SLASH);
                }
                builder.Append(segment);
            }
            return builder.ToString();
        }

        /// <summary>Gop cac dau gach cheo lap va bo dau gach cheo o hai dau.</summary>
        private static string Collapse(string path)
        {
            string result = path.Replace(BACK_SLASH, SLASH);
            while (result.Contains("//"))
            {
                result = result.Replace("//", "/");
            }
            return result.Trim(SLASH);
        }
    }
}
