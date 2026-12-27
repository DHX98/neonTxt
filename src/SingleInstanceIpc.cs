using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NeonTxt
{
    public class SingleInstanceIpc : IDisposable
    {
        private const string MutexName = "Local\\neonTxt_SingleInstance_v1";
        private const string PipeName = "neonTxt_SingleInstance_Pipe_v1";

        private Mutex _mutex;
        private CancellationTokenSource _cts;
        private bool _isPrimary;

        public bool IsPrimary { get { return _isPrimary; } }

        public bool AcquireOrForward(string fileArg, bool forceNewWindow)
        {
            if (forceNewWindow)
            {
                _isPrimary = false;
                return true;
            }

            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (createdNew)
            {
                _isPrimary = true;
                return true;
            }

            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(1200);
                    string payload = string.IsNullOrEmpty(fileArg) ? "__NEW__" : fileArg;
                    byte[] data = Encoding.UTF8.GetBytes(payload);
                    client.Write(data, 0, data.Length);
                    client.Flush();
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        public void StartListening(Action<string> onMessage)
        {
            if (!_isPrimary) return;
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            Task.Run(delegate
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                        {
                            IAsyncResult ar = server.BeginWaitForConnection(null, null);
                            int idx = WaitHandle.WaitAny(new WaitHandle[] { ar.AsyncWaitHandle, token.WaitHandle });
                            if (idx != 0) break;
                            server.EndWaitForConnection(ar);

                            using (var ms = new MemoryStream())
                            {
                                byte[] buf = new byte[1024];
                                int read;
                                while ((read = server.Read(buf, 0, buf.Length)) > 0)
                                {
                                    ms.Write(buf, 0, read);
                                }
                                string msg = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                                if (onMessage != null)
                                {
                                    onMessage(msg);
                                }
                            }
                        }
                    }
                    catch
                    {
                        if (token.IsCancellationRequested) break;
                        Thread.Sleep(150);
                    }
                }
            });
        }

        public void Dispose()
        {
            try
            {
                if (_cts != null)
                {
                    _cts.Cancel();
                    _cts.Dispose();
                    _cts = null;
                }
            }
            catch { }

            try
            {
                if (_mutex != null)
                {
                    if (_isPrimary) _mutex.ReleaseMutex();
                    _mutex.Dispose();
                    _mutex = null;
                }
            }
            catch { }
        }
    }
}
