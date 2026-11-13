using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Net;
using System.Web.Http;
using System;
using FSS.API.Utility;

public class FileStreamProvider : MultipartFormDataStreamProvider
{
    // Fields
    public Dictionary<string, string> FILE_NAME_DIC;
    private bool keepOriginalFileName;
    private bool noOverwrite;

    // Methods
    public FileStreamProvider(string _path, bool _keepOriginalFileName, bool _noOverwrite) : base(_path)
    {
        this.FILE_NAME_DIC = new Dictionary<string, string>();
        this.keepOriginalFileName = _keepOriginalFileName;
        this.noOverwrite = _noOverwrite;
    }

    public override string GetLocalFileName(HttpContentHeaders headers)
    {
        string path = headers.ContentDisposition.FileName.Trim(new char[] { '"' });
        string extension = Path.GetExtension(path);
        if (!Util.IsAllowedExtension(extension))
        {
            throw new HttpResponseException(HttpStatusCode.UnsupportedMediaType);
        }
        string str3 = null;
        if (!(!this.keepOriginalFileName || this.noOverwrite))
        {
            str3 = path;
        }
        else
        {
            string str4 = path;
            if (!string.IsNullOrWhiteSpace(extension))
            {
                str4 = path.Substring(0, path.LastIndexOf(extension));
            }
            int num2 = 0;
            do
            {
                if (!this.keepOriginalFileName || !this.noOverwrite)
                {
                    str3 = $"{Guid.NewGuid().ToString()}{extension}";
                }
                else
                {
                    str3 = $"{str4}{((num2 == 0) ? "" : num2.ToString())}{extension}";
                    num2++;
                }
            }
            while (File.Exists($"{base.RootPath}\\{str3}"));
        }
        this.FILE_NAME_DIC.Add(str3, path);
        return str3;
    }
}

