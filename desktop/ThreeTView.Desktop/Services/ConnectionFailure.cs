using System.Net.Http;
namespace ThreeTView.Desktop.Services;
// Never expose exception messages, URLs, certificate subjects or credential data.
public static class ConnectionFailure {
    public static bool IsCode(string? code)=>code is "connection-dns" or "connection-tcp" or "connection-tls" or "connection-proxy" or "connection-timeout" or "tls-hostname" or "tls-chain" or "tls-validity" or "tls-pin" or "tls-certificate-missing";
    public static string Classify(Exception error,string? certificateFailure=null) {
        if(error is TaskCanceledException)return "connection-timeout";
        if(error is not HttpRequestException request)return "session-failed";
#if WIN7
        if(IsCode(certificateFailure))return certificateFailure!;
        return (request.InnerException as System.Net.WebException)?.Status switch {
            System.Net.WebExceptionStatus.NameResolutionFailure=>"connection-dns",
            System.Net.WebExceptionStatus.ConnectFailure=>"connection-tcp",
            System.Net.WebExceptionStatus.ProxyNameResolutionFailure=>"connection-proxy",
            System.Net.WebExceptionStatus.Timeout=>"connection-timeout",
            System.Net.WebExceptionStatus.TrustFailure or System.Net.WebExceptionStatus.SecureChannelFailure=>"connection-tls",
            _=>"session-failed"
        };
#elif NETCOREAPP3_1
        // 3.1 exposes transport errors through the inner exception.
        for(Exception? cause=request.InnerException;cause!=null;cause=cause.InnerException){
            if(cause is System.Security.Authentication.AuthenticationException)
                return IsCode(certificateFailure)?certificateFailure!:"connection-tls";
            if(cause is System.Net.Sockets.SocketException socket)
                return socket.SocketErrorCode switch {
                    System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.TryAgain or System.Net.Sockets.SocketError.NoData=>"connection-dns",
                    System.Net.Sockets.SocketError.TimedOut=>"connection-timeout",
                    _=>"connection-tcp"
                };
            if(cause is System.Net.WebException { Status:System.Net.WebExceptionStatus.ProxyNameResolutionFailure })return "connection-proxy";
            if(cause is TimeoutException)return "connection-timeout";
        }
        // Newer hosts can still supply a typed category without an inner exception.
        return typeof(HttpRequestException).GetProperty("HttpRequestError")?.GetValue(request)?.ToString() switch {
            "NameResolutionError"=>"connection-dns",
            "ConnectionError"=>"connection-tcp",
            "ProxyTunnelError"=>"connection-proxy",
            "SecureConnectionError"=>IsCode(certificateFailure)?certificateFailure!:"connection-tls",
            _=>IsCode(certificateFailure)?certificateFailure!:"session-failed"
        };
#else
        return request.HttpRequestError switch {
            HttpRequestError.NameResolutionError=>"connection-dns",
            HttpRequestError.ConnectionError=>"connection-tcp",
            HttpRequestError.ProxyTunnelError=>"connection-proxy",
            HttpRequestError.SecureConnectionError=>IsCode(certificateFailure)?certificateFailure!:"connection-tls",
            _=>"session-failed"
        };
#endif
    }
    public static string Message(string code)=>(code switch {
        "connection-dns"=>"Không phân giải được tên miền máy chủ trên mạng này.",
        "connection-tcp"=>"Không mở được kết nối đến máy chủ. Mạng hoặc proxy có thể chặn đường kết nối.",
        "connection-proxy"=>"Không thiết lập được đường hầm HTTPS qua proxy.",
        "connection-timeout"=>"Kết nối đăng ký thiết bị quá thời gian chờ.",
        "tls-hostname"=>"Tên miền trên chứng chỉ không khớp máy chủ. Kết nối đã bị chặn.",
        "tls-chain"=>"Windows chưa xác minh được chuỗi chứng chỉ hoặc trạng thái thu hồi của máy chủ. Kết nối đã bị chặn.",
        "tls-validity"=>"Chứng chỉ chưa có hiệu lực hoặc đã hết hạn theo giờ Windows. Hãy kiểm tra ngày/giờ máy.",
        "tls-pin"=>"Chứng chỉ nhận được không khớp pin của bộ cài. Kết nối đã bị chặn.",
        "tls-certificate-missing"=>"Máy chủ chưa cung cấp chứng chỉ TLS hợp lệ.",
        _=>"Không hoàn tất được kết nối TLS đến máy chủ."
    })+$" Mã lỗi: {SafeCode(code)}.";
    public static string SafeCode(string? code)=>IsCode(code)?code!:"connection-tls";
}
