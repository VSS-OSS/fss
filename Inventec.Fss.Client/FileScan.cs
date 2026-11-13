using Inventec.Core;
using Inventec.Fss.Utility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Inventec.Fss.Client
{
    public class FileScan
    {
        public static List<FileUploadInfo> GetFile(string clientCode, string foldername, string baseUri = "")
        {
            List<FileUploadInfo> result = new List<FileUploadInfo>();
            try
            {
                if (!String.IsNullOrEmpty(foldername))
                {
                    using (var client = new HttpClient())
                    {
                        client.BaseAddress = new Uri(!String.IsNullOrEmpty(baseUri) ? baseUri : FssConstant.BASE_URI);
                        client.DefaultRequestHeaders.Accept.Clear();
                        client.Timeout = new TimeSpan(0, 0, FssConstant.TIME_OUT);
                        client.DefaultRequestHeaders.Add(FssConstant.HEADER_CLIENT_CODE, clientCode);
                        client.DefaultRequestHeaders.Add(FssConstant.HEADER_STORAGE_MODE, FssConstant.STORAGE_MODE);

                        string requestedUrl = FssConstant.SCAN_URI;

                        ApiParam apiParam = new ApiParam();
                        CommonParam commonParam = new CommonParam();

                        apiParam.CommonParam = commonParam;
                        apiParam.ApiData = foldername;

                        HttpResponseMessage resp = client.PostAsJsonAsync(requestedUrl, apiParam).Result;
                        if (!resp.IsSuccessStatusCode)
                        {
                            //LogSystem.Error(string.Format("Loi khi goi API: {0}{1}. StatusCode: {2}. Input: {3}.", client.BaseAddress.AbsoluteUri, requestedUrl, resp.StatusCode.GetHashCode(), Utils.SerializeObject(data, false)));
                            throw new Exception("StatusCode:" + resp.StatusCode);
                        }
                        string responseData = resp.Content.ReadAsStringAsync().Result;
                        try
                        {
                            Inventec.Core.ApiResultObject<List<FileUploadInfo>> rs = Newtonsoft.Json.JsonConvert.DeserializeObject<Inventec.Core.ApiResultObject<List<FileUploadInfo>>>(responseData);
                            if (rs != null && rs.Success)
                            {
                                result = rs.Data;
                            }
                        }
                        catch (Exception ex)
                        {
                            throw ex;
                        }
                    }
                }
            }
            catch (FileScanException ex)
            {
                throw ex;
            }
            catch (Exception ex)
            {
                throw new FileScanException("Exception when scan file", ex);
            }
            return result;
        }
    }
}
