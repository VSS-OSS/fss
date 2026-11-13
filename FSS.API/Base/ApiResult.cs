using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using System.Web.Http.Controllers;
using System.IO;
using System.Net.Http.Headers;
using Inventec.Common.Logging;

namespace FSS.API.Base
{
    public class ApiResult : IHttpActionResult
    {
        private object resultValue;
        private HttpActionContext actionContext;

        public ApiResult(object value, HttpActionContext context)
        {
            resultValue = value;
            actionContext = context;
        }

        /// <summary>
        /// Xu ly ket qua truoc khi tra ve client
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public Task<HttpResponseMessage> ExecuteAsync(CancellationToken cancellationToken)
        {
            string temp = "";
            try
            {
                HttpContent content = null;
                if (resultValue != null)
                {
                    if (resultValue.GetType() == typeof(bool) || resultValue.GetType() == typeof(Boolean))
                    {
                        temp = resultValue.ToString().ToLower();
                        content = new StringContent(temp);
                    }
                    else if (resultValue.GetType().IsPrimitive || resultValue.GetType() == typeof(string))
                    {
                        temp = resultValue + "";
                        content = new StringContent(temp);
                    }
                    else
                    {
                        temp = JsonConvert.SerializeObject(resultValue);
                        content = new StringContent(temp);
                    }
                }
                
                var response = new HttpResponseMessage()
                {
                    Content = content,
                    RequestMessage = actionContext.Request
                };
                LogSystem.Debug(string.Format("Output: {0}", temp));
                return Task.FromResult(response);
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
            return null;
        }
    }
}