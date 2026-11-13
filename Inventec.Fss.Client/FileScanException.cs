using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace Inventec.Fss.Client
{
    public class FileScanException : Exception
    {
        public HttpStatusCode StatusCode { get; set; }

        public FileScanException()
        {
        }

        public FileScanException(string message, Exception inner)
            : base(message, inner)
        {
        }

        public FileScanException(HttpStatusCode statusCode, string message)
            : base(message)
        {
            this.StatusCode = statusCode;
        }
    }
}
