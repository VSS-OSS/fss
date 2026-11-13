using Inventec.Common.Logging;
using Inventec.Fss.Utility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web;
using System.Web.Hosting;

namespace FSS.API.Utility
{
    public class FolderHelper
    {
        private static readonly string FolderLinks = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FolderLinks");

        private static readonly object _cacheLock = new List<string>();
        private static DateTime _lastLoadTimeUtc = DateTime.MinValue;

        private static System.Threading.Timer _timer;
        private static readonly object _lock = new object();
        private static bool IsRunning;

        #region Timmer
        // Cấu hình chu kỳ quét (vd: 6 tiếng)
        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

        public static void Start()
        {
            // Bắt đầu sau 30s, sau đó lặp lại mỗi 6 tiếng
            _timer = new System.Threading.Timer(OnTimerElapsed, null, TimeSpan.FromSeconds(30), Interval);
        }

        private static void OnTimerElapsed(object state)
        {
            lock (_lock)
            {
                if (IsRunning)
                    return; // Đang chạy, bỏ qua để tránh chạy song song

                IsRunning = true;
            }

            try
            {
                RebuildIndex();
            }
            catch (Exception ex)
            {
                // Ghi log lỗi, ví dụ:
                LogSystem.Error(ex);
            }
            finally
            {
                lock (_lock)
                {
                    IsRunning = false;
                }
            }
        }

        public static void Stop()
        {
            if (_timer != null)
            {
                _timer.Dispose();
            }
        }
        #endregion

        #region ====== Public API ======

        /// <summary>
        /// Tạo hoặc cập nhật lại file index từ thư mục gốc.
        /// Tự động tránh chạy trùng bằng lock file.
        /// </summary>
        private static void RebuildIndex()
        {
            try
            {
                if (!String.IsNullOrWhiteSpace(Constant.VIRTUAL_DIRECTORY_SCAN) && !String.IsNullOrWhiteSpace(Constant.ALLOWED_CLIENT_CODE_SCAN))
                {
                    string[] clientScans = Constant.ALLOWED_CLIENT_CODE_SCAN.Split('|');
                    foreach (string clientCode in clientScans)
                    {
                        if (!String.IsNullOrEmpty(clientCode))
                        {
                            string[] virtualDirectoryScan = Constant.VIRTUAL_DIRECTORY_SCAN.Split('|');
                            foreach (string virDir in virtualDirectoryScan)
                            {
                                if (!String.IsNullOrEmpty(virDir))
                                {
                                    var buffer = new StringBuilder(8192);
                                    int total = 0;

                                    if (!Directory.Exists(FolderLinks))
                                    {
                                        Directory.CreateDirectory(FolderLinks);
                                    }
                                    string _tempFile = Path.Combine(FolderLinks, $"{virDir}_{clientCode}.temp");
                                    string _indexFile = Path.Combine(FolderLinks, $"{virDir}_{clientCode}.txt");
                                    using (var writer = new StreamWriter(_tempFile, false, Encoding.UTF8))
                                    {
                                        string virDirectoryPath = HostingEnvironment.MapPath(string.Format("\\{0}\\{1}", virDir, clientCode));
                                        if (Directory.Exists(virDirectoryPath))
                                        {
                                            foreach (var dir in Directory.EnumerateDirectories(virDirectoryPath, "*", SearchOption.AllDirectories))
                                            {
                                                buffer.AppendLine(dir);
                                                total++;
                                                if (buffer.Length > 100000)
                                                {
                                                    writer.Write(buffer.ToString());
                                                    buffer.Clear();
                                                }
                                                if (total % 5000 == 0)
                                                    Thread.Sleep(1);
                                            }

                                            if (buffer.Length > 0)
                                                writer.Write(buffer.ToString());
                                        }
                                    }

                                    if (File.Exists(_indexFile))
                                    {
                                        File.Replace(_tempFile, _indexFile, null);
                                    }
                                    else
                                    {
                                        File.Move(_tempFile, _indexFile);
                                    }

                                    _lastLoadTimeUtc = DateTime.MinValue;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
                return;
            }
        }

        /// <summary>
        /// Tìm kiếm các thư mục chứa từ khóa (không phân biệt hoa/thường)
        /// </summary>
        public static IEnumerable<string> Search(string fileName, string keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                yield break;

            List<string> _cachedFolders = new List<string>();

            foreach (var indexFile in Directory.EnumerateFiles(FolderLinks, "*.txt", SearchOption.TopDirectoryOnly))
            {
                if (indexFile.EndsWith(fileName))
                {
                    var lastWrite = File.GetLastWriteTimeUtc(indexFile);
                    if (_cachedFolders.Count == 0 || lastWrite > _lastLoadTimeUtc)
                    {
                        lock (_cacheLock)
                        {
                            // Double check để tránh reload trùng
                            if (_cachedFolders.Count == 0 || lastWrite > _lastLoadTimeUtc)
                            {
                                _cachedFolders.AddRange(File.ReadAllLines(indexFile, Encoding.UTF8).ToList());
                                _lastLoadTimeUtc = lastWrite;
                            }
                        }
                    }
                }
            }

            keyword = keyword.Trim();
            foreach (var path in _cachedFolders)
            {
                if (path.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    yield return path;
            }
        }

        #endregion
    }
}
