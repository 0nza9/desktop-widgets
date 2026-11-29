using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Security.Credentials.UI;

namespace PhotoFrame
{
    // Windows Hello prompt (the same PIN / face / fingerprint as the Windows sign-in).
    // Windows shows and checks the PIN itself: this app only receives "verified" or not.
    static class Hello
    {
        [ComImport, Guid("39E050C3-4E74-441A-8DC0-B81104DF949C"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        interface IUserConsentVerifierInterop
        {
            IAsyncOperation<UserConsentVerificationResult> RequestVerificationForWindowAsync(
                IntPtr appWindow, [MarshalAs(UnmanagedType.HString)] string message, [In] ref Guid riid);
        }

        public static void CheckAvailable(Dispatcher d, Action<bool> done)
        {
            try
            {
                var op = UserConsentVerifier.CheckAvailabilityAsync();
                op.Completed = delegate(IAsyncOperation<UserConsentVerifierAvailability> o, AsyncStatus s)
                {
                    bool ok = s == AsyncStatus.Completed && o.GetResults() == UserConsentVerifierAvailability.Available;
                    d.BeginInvoke(new Action(delegate { done(ok); }));
                };
            }
            catch { d.BeginInvoke(new Action(delegate { done(false); })); }
        }

        // done(verified, message)
        public static void Verify(IntPtr hwnd, string prompt, Dispatcher d, Action<bool, string> done)
        {
            try
            {
                var factory = (IUserConsentVerifierInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(UserConsentVerifier));
                Guid iid = typeof(IAsyncOperation<UserConsentVerificationResult>).GUID;
                var op = factory.RequestVerificationForWindowAsync(hwnd, prompt, ref iid);
                op.Completed = delegate(IAsyncOperation<UserConsentVerificationResult> o, AsyncStatus s)
                {
                    var r = s == AsyncStatus.Completed ? o.GetResults() : UserConsentVerificationResult.Canceled;
                    d.BeginInvoke(new Action(delegate { done(r == UserConsentVerificationResult.Verified, Describe(r)); }));
                };
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                d.BeginInvoke(new Action(delegate { done(false, "Windows Hello error: " + msg); }));
            }
        }

        static string Describe(UserConsentVerificationResult r)
        {
            switch (r)
            {
                case UserConsentVerificationResult.Verified: return "";
                case UserConsentVerificationResult.Canceled: return "Cancelled";
                case UserConsentVerificationResult.DeviceNotPresent:
                case UserConsentVerificationResult.NotConfiguredForUser: return "Windows Hello is not set up";
                case UserConsentVerificationResult.DisabledByPolicy: return "Windows Hello is disabled by policy";
                case UserConsentVerificationResult.RetriesExhausted: return "Too many attempts";
                default: return "Not verified";
            }
        }
    }
}
