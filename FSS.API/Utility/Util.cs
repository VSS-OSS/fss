using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;

namespace FSS.API.Utility
{
    public class Util
    {
        public static bool IsAllowedExtension(string extension)
        {
            return extension != null && Constant.ALLOWED_EXTENSION.Contains(extension.ToLower());
        }

        public static bool IsAllowedClientCode(string clientCode)
        {
            return clientCode != null && Constant.ALLOWED_CLIENT_CODE.Contains(clientCode);
        }

        public static bool IsValidPath(string path)
        {
            return path == null || Regex.IsMatch(path, "");
        }
        public static bool IsAllowedClientCodeScan(string clientCode)
        {
            return clientCode != null && Constant.ALLOWED_CLIENT_CODE_SCAN != null && Constant.ALLOWED_CLIENT_CODE_SCAN.Split('|').Contains(clientCode);
        }

        public static string VirtualDirectoryScan(string clientCode)
        {
            return Constant.VIRTUAL_DIRECTORY_SCAN;
        }

    }
}