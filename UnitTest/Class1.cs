using Inventec.Fss.Client;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ClassLibrary1
{
    public class Class1
    {
        public static void Main(string[] args)
        {
            MemoryStream stream = FileDownload.GetFile("682fc2b8263b951d1c41eb25", "http://localhost:23030/");
            //Stream stream = FileDownload.GetFile("\\Upload\\EMR\\202505\\000000156204\\0e9d7524-d281-4b9d-856e-ac9cd290c414.pdf", "http://emrtest.onelink.vn/");

            string desFileJoined = Path.Combine(Path.GetTempPath(), "test"+DateTime.Now.ToString("yyyyMMddHHmmss")+".pdf");
            // Save the stream to the file
            using (var fileStream = new FileStream(desFileJoined, FileMode.Create, FileAccess.Write))
            {
                stream.CopyTo(fileStream);
            }


            //using (Stream currentStream = File.Open(desFileJoined, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
            //{

            //    var pdfConcat = new iTextSharp.text.pdf.PdfConcatenate(currentStream);


            //    List<int> pages = new List<int>();
            //    stream.Position = 0;
            //    using (var pdfReader = new iTextSharp.text.pdf.PdfReader(stream))
            //    {
            //        for (int i = 0; i <= pdfReader.NumberOfPages; i++)
            //        {
            //            pages.Add(i);
            //        }
            //        pdfReader.SelectPages(pages);
            //        pdfConcat.AddPages(pdfReader);

            //    }
            //    try
            //    {
            //        pdfConcat.Close();
            //    }
            //    catch { }
            //}

            //Stream stream1 = FileDownload.GetFile("\\Upload\\EMR\\123\\ec352654-790c-4d01-96b8-c741812bfaf1.pdf", "http://localhost:23030/");

            //FileDelete.DeleteFile("EMR", "6824420b32d0c0987cd31e0a", "http://localhost:23030/");
            //FileDelete.DeleteFile("EMR", "\\Upload\\EMR\\123\\ec352654-790c-4d01-96b8-c741812bfaf1.pdf", "http://localhost:23030/");
        }
    }
}
