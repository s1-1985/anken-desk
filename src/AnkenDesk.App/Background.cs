using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AnkenDesk.App
{
    /// <summary>Outlookの操作中に出す「お待ちください」の画面。操作が終わるまで閉じられない。</summary>
    internal sealed class ProgressForm : Form
    {
        private bool _allowClose;
        private readonly Label _message;
        private readonly Button? _cancel;

        public ProgressForm(string message, Action? cancel = null)
        {
            UiStyle.Apply(this);
            Text = "処理中";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(520, cancel == null ? 150 : 182);

            _message = new Label { Text = message, Left = 20, Top = 20, Width = 480, Height = 56 };
            Controls.Add(_message);
            Controls.Add(new ProgressBar { Left = 20, Top = 90, Width = 480, Height = 24, Style = ProgressBarStyle.Marquee });
            if (cancel != null)
            {
                _cancel = UiStyle.CreateButton("中止する", false, 128);
                _cancel.SetBounds(372, 128, 128, UiStyle.ButtonHeight);
                _cancel.Click += (s, e) =>
                {
                    _cancel.Enabled = false;
                    _message.Text = "中止を確認しています。処理が止まるまでお待ちください。";
                    cancel();
                };
                Controls.Add(_cancel);
            }
        }

        public void Report(string message)
        {
            if (!IsDisposed && _cancel?.Enabled == true) _message.Text = message;
        }

        public void CloseWhenDone()
        {
            _allowClose = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
            }

            base.OnFormClosing(e);
        }
    }

    internal static class Background
    {
        /// <summary>
        /// 時間のかかる処理（Outlookの操作）を、別の STA スレッドで行い、その間「お待ちください」を出す。
        /// COMのオブジェクトは、work の中で作って、work の中で解放すること。
        /// </summary>
        public static T Run<T>(IWin32Window owner, string message, Func<T> work)
        {
            using (var dialog = new ProgressForm(message))
                return Run(owner, dialog, work, CancellationToken.None);
        }

        public static T RunCancelable<T>(IWin32Window owner, string message, Func<CancellationToken, IProgress<string>, T> work)
        {
            using (var stop = new CancellationTokenSource())
            using (var dialog = new ProgressForm(message, stop.Cancel))
            {
                var progress = new Progress<string>(dialog.Report);
                return Run(owner, dialog, () => work(stop.Token, progress), stop.Token);
            }
        }

        private static T Run<T>(IWin32Window owner, ProgressForm dlg, Func<T> work, CancellationToken cancellation)
        {
            T result = default!;
            Exception? error = null;
            dlg.Shown += (s, e) =>
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        result = work();
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    finally
                    {
                        dlg.BeginInvoke((Action)dlg.CloseWhenDone);
                    }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Start();
            };
            dlg.ShowDialog(owner);

            if (error != null)
            {
                if (error is OperationCanceledException && cancellation.IsCancellationRequested)
                    cancellation.ThrowIfCancellationRequested();
                throw new InvalidOperationException(error.Message, error);
            }

            return result;
        }
    }
}
