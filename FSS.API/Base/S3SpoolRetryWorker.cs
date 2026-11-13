using FSS.API.Utility;
using Inventec.Common.Logging;
using System;
using System.Collections.Generic;
using System.Threading;

namespace FSS.API.Base
{
    /// <summary>
    /// Tien trinh nen quet hang doi va day lai cac file chua len duoc S3.
    /// Cach to chuc bam theo FolderHelper de dong bo voi phan con lai cua FSS:
    /// mot Timer tinh, mot co IsRunning de khong bao gio chay chong lan.
    /// </summary>
    public class S3SpoolRetryWorker
    {
        private static Timer _timer;
        private static readonly object _lock = new object();
        private static bool _isRunning;

        /// <summary>Bat tien trinh quet. Khong lam gi neu chua cau hinh S3 hoac chu ky quet &lt;= 0.</summary>
        public static void Start()
        {
            try
            {
                if (!IsS3StorageEnabled())
                {
                    LogSystem.Info("Che do luu tru S3 chua bat - khong khoi dong tien trinh day lai S3.");
                    return;
                }

                if (S3Setting.RETRY_INTERVAL_SECONDS <= 0)
                {
                    LogSystem.Info("fss.s3.retry.intervalSeconds <= 0 - khong khoi dong tien trinh day lai S3.");
                    return;
                }

                TimeSpan interval = TimeSpan.FromSeconds(S3Setting.RETRY_INTERVAL_SECONDS);
                _timer = new Timer(OnTimerElapsed, null, TimeSpan.FromSeconds(30), interval);
                LogSystem.Info("Da khoi dong tien trinh day lai S3, chu ky " + S3Setting.RETRY_INTERVAL_SECONDS + "s. " + S3Setting.DescribeForLog());
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
        }

        public static void Stop()
        {
            if (_timer != null)
            {
                _timer.Dispose();
                _timer = null;
            }
        }

        /// <summary>Chay mot luot quet ngay lap tuc. Tra ve so file da day len thanh cong.</summary>
        public static int RunOnce()
        {
            int uploaded = 0;

            List<S3SpoolItem> items = S3SpoolStore.List();
            foreach (S3SpoolItem item in items)
            {
                try
                {
                    if (item.NextAttemptUtc > DateTime.UtcNow)
                    {
                        continue;
                    }

                    if (item.IsExhausted && item.Attempts >= S3Setting.RETRY_MAX_ATTEMPTS * 2)
                    {
                        // Da vuot xa nguong: van giu file va giu muc trong hang doi, nhung gian thua ra
                        // de khong quay S3 lien tuc. Van hanh phai vao xu ly tay.
                        item.NextAttemptUtc = DateTime.UtcNow.AddMinutes(30);
                        S3SpoolStore.Save(item);
                        continue;
                    }

                    if (S3StorageService.Retry(item, IsDeleteLocalOnSuccess(item.ClientCode)))
                    {
                        uploaded++;
                    }
                }
                catch (Exception ex)
                {
                    LogSystem.Error("Loi khi day lai muc hang doi key=" + item.ObjectKey + ": " + ex.Message);
                }
            }

            WarnIfStuck();
            return uploaded;
        }

        private static void OnTimerElapsed(object state)
        {
            lock (_lock)
            {
                if (_isRunning)
                {
                    return;
                }
                _isRunning = true;
            }

            try
            {
                RunOnce();
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
            finally
            {
                lock (_lock)
                {
                    _isRunning = false;
                }
            }
        }

        /// <summary>Ghi log canh bao khi hang doi un lau hoac co muc da het luot thu.</summary>
        private static void WarnIfStuck()
        {
            try
            {
                S3SpoolStatus status = S3SpoolStore.GetStatus();
                if (status.Alert)
                {
                    LogSystem.Error(String.Format(
                        "CANH BAO S3: {0} file dang cho day len S3, {1} file da het luot thu, file cho lau nhat {2} phut (key={3}). Bucket={4}.",
                        status.PendingCount, status.ExhaustedCount, status.OldestPendingMinutes, status.OldestPendingKey, status.Bucket));
                }
            }
            catch (Exception ex)
            {
                LogSystem.Error(ex);
            }
        }

        /// <summary>Co duong nao dan file len S3 hay khong. Xet ca che do rieng cua tung client.</summary>
        public static bool IsS3StorageEnabled()
        {
            return StorageModeUtil.AnyConfiguredModeUsesS3() && S3Setting.IsConfigured();
        }

        /// <summary>
        /// Chi xoa ban tren dia khi che do cua chinh client do la S3Only.
        /// Phai xet theo tung muc: moi client co the duoc FSS chot mot che do khac nhau, lay che do
        /// chung ma ap cho tat ca thi se xoa nham ban tren dia cua client dang chay PhysicalAndS3.
        /// </summary>
        public static bool IsDeleteLocalOnSuccess(string clientCode)
        {
            return StorageModeUtil.GetConfiguredMode(clientCode) == StorageMode.S3Only;
        }
    }
}
