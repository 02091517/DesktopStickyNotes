using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace DesktopStickyNotes
{
    public class Program
    {
        private static Mutex _singleInstanceMutex;
        private static EventWaitHandle _bringToFrontEvent;
        private static volatile bool _stopListener;

        public static void Log(string msg)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string logFile = Path.Combine(dir, "app.log");
                if (File.Exists(logFile) && new FileInfo(logFile).Length > 262144)
                {
                    File.WriteAllText(logFile, DateTime.Now.ToString("HH:mm:ss.fff") + " [Log rotated]" + Environment.NewLine);
                }
                File.AppendAllText(logFile, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine);
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            const string mutexName = "DesktopStickyNotes_SingleInstance_Mutex_v1";
            const string eventName = "DesktopStickyNotes_BringToFront_Event_v1";

            Log("Main start");

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log("UnhandledException: " + e.ExceptionObject);
            };

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, mutexName, out createdNew);
            if (!createdNew)
            {
                Log("Secondary instance signaling bring-to-front");
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(eventName))
                    {
                        ev.Set();
                    }
                }
                catch (Exception ex)
                {
                    Log("Signal failed: " + ex);
                }
                return;
            }

            _bringToFrontEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log("DispatcherUnhandledException: " + e.Exception);
                MessageBox.Show("便签发生异常：\n" + e.Exception.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };

            AppController controller = new AppController();
            app.Startup += delegate
            {
                try
                {
                    Log("Calling controller.Start()");
                    controller.Start();
                    Log("controller.Start() finished");
                }
                catch (Exception ex)
                {
                    Log("Startup error: " + ex);
                    MessageBox.Show("启动便签失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                Thread listener = new Thread(delegate()
                {
                    while (!_stopListener)
                    {
                        if (_bringToFrontEvent.WaitOne(500))
                        {
                            if (_stopListener) break;
                            Log("Received bring-to-front signal");
                            if (Application.Current != null)
                            {
                                Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    controller.ShowAllNotes();
                                }));
                            }
                        }
                    }
                });
                listener.IsBackground = true;
                listener.Start();
            };
            app.Exit += delegate
            {
                _stopListener = true;
                try { _bringToFrontEvent.Set(); } catch { }
                try { _bringToFrontEvent.Dispose(); } catch { }
                controller.Dispose();
                if (_singleInstanceMutex != null)
                {
                    try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                    _singleInstanceMutex.Dispose();
                }
            };

            app.Run();
        }
    }
}
