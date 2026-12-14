using System.Threading;

namespace AnkenDesk.App
{
    /// <summary>メール追跡を同時に2つ動かさない（起動時・定期の追跡と「今すぐ追跡」・追跡画面の5分ごとの追跡）。</summary>
    internal static class MailSyncGate
    {
        private static int _busy;

        public static bool TryEnter() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

        public static bool IsBusy => Volatile.Read(ref _busy) != 0;

        public static void Exit() => Interlocked.Exchange(ref _busy, 0);
    }
}
