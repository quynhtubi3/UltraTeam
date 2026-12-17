using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ThreeTViewDeployment {
    // Deployment diagnostics only. Never disables ordinary chain/name validation.
    public static class TlsPinCheck {
        public static bool Accept(X509Certificate certificate, SslPolicyErrors errors, string expected) {
            if(certificate == null || errors != SslPolicyErrors.None || expected == null || expected.Length != 64) return false;
            using(var sha=SHA256.Create()) {
                string actual=BitConverter.ToString(sha.ComputeHash(certificate.GetRawCertData())).Replace("-", "");
                return String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            }
        }
        public static void Validate(string address, int port, string hostname, string expected) {
            using(var client=new TcpClient()) {
                var pending=client.BeginConnect(address, port, null, null);
                using(var wait=pending.AsyncWaitHandle) {
                    if(!wait.WaitOne(5000)) throw new TimeoutException("TLS probe connect timeout");
                    client.EndConnect(pending);
                }
                using(var stream=new SslStream(client.GetStream(), false,
                    (sender, certificate, chain, errors)=>Accept(certificate, errors, expected))) {
                    stream.ReadTimeout=5000;stream.WriteTimeout=5000;
                    stream.AuthenticateAsClient(hostname, null, SslProtocols.Tls12, true);
                    if(!stream.IsAuthenticated || !stream.IsEncrypted) throw new IOException("TLS authentication failed");
                }
            }
        }
    }
}
