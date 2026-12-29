using System.Text.RegularExpressions;

namespace ThreeTView.Desktop.Services;

public readonly record struct RemoteCredential(string Id,string Password);

// One clipboard payload carries both fields so the receiving machine can fill
// them with a single paste. Labels are kept so the text still reads naturally
// when it is forwarded through chat, and the parser also accepts the legacy
// 24-hex identity used before numeric IDs.
public static class RemoteCredentialText {
    public const string Header="3TViewer";
    private static readonly string[] IdLabels=["mã thiết bị","mã máy","số id","tài khoản","account","user","id"];
    private static readonly string[] PasswordLabels=["mật khẩu tạm thời","mật khẩu","mat khau","password","pass","pin","mk"];
    private static readonly Regex NumericIdPattern=new(@"(?<!\d)([1-9]\d{7})(?!\d)",RegexOptions.CultureInvariant);
    private static readonly Regex NumericPasswordPattern=new(@"(?<!\d)([1-9]\d{3})(?!\d)",RegexOptions.CultureInvariant);
    private static readonly Regex LegacyIdPattern=new(@"\b[0-9A-Fa-f]{24}\b",RegexOptions.CultureInvariant);
    private static readonly Regex LegacyPasswordPattern=new(@"\b[0-9A-Za-z]{12}\b",RegexOptions.CultureInvariant);

    public static string Format(string id,string password)=>Header+"\nID: "+id+"\nMật khẩu: "+password;

    public static bool TryParse(string? text,out RemoteCredential credential,out bool labeled){
        credential=default;labeled=false;
        if(text is null || string.IsNullOrWhiteSpace(text) || text.Length>4096)return false;
        var id=TakeId(FindLabeled(text,IdLabels));
        var password=TakePassword(FindLabeled(text,PasswordLabels),id is not null && !EnrollmentClient.NumericId(id));
        labeled=id is not null && password is not null;
        if(!labeled && !TryParseUnlabeled(text,out id,out password))return false;
        if(id is null || password is null)return false;
        if(EnrollmentClient.NumericId(id)){if(!EnrollmentClient.NumericPassword(password))return false;}
        else if(id.Length!=24 || !id.All(Uri.IsHexDigit) || password.Length!=12 || !password.All(char.IsAsciiLetterOrDigit))return false;
        credential=new(id,password);return true;
    }

    private static string? FindLabeled(string text,string[] labels){
        foreach(var raw in text.Split('\n')){
            var line=raw.Trim().TrimStart('-','*','•');
            foreach(var label in labels){
                if(!line.StartsWith(label,StringComparison.OrdinalIgnoreCase))continue;
                var rest=line[label.Length..].TrimStart();
                if(rest.Length>0 && rest[0] is ':' or '=')rest=rest[1..].Trim();
                if(rest.Length>0)return rest;
            }
        }
        return null;
    }

    private static string? TakeId(string? value){
        if(value is null)return null;
        var compact=value.Replace(" ","").Replace("-","");
        if(compact.Length>=24 && compact[..24].All(Uri.IsHexDigit))return compact[..24].ToUpperInvariant();
        if(compact.Length>=8 && EnrollmentClient.NumericId(compact[..8]))return compact[..8];
        return null;
    }

    private static string? TakePassword(string? value,bool legacy){
        if(value is null)return null;
        var compact=value.Trim().Replace(" ","").ToUpperInvariant();
        if(legacy)return compact.Length>=12 && compact[..12].All(char.IsAsciiLetterOrDigit)?compact[..12]:null;
        return compact.Length>=4 && EnrollmentClient.NumericPassword(compact[..4])?compact[..4]:null;
    }

    private static bool TryParseUnlabeled(string text,out string? id,out string? password){
        id=null;password=null;
        var identity=NumericIdPattern.Match(text);
        if(identity.Success){
            id=identity.Groups[1].Value;
            var remainder=text.Remove(identity.Index,identity.Length);
            var secret=NumericPasswordPattern.Match(remainder);
            if(secret.Success)password=secret.Groups[1].Value;
            return password is not null;
        }
        var legacy=LegacyIdPattern.Match(text);
        if(!legacy.Success)return false;
        id=legacy.Value.ToUpperInvariant();
        var rest=text.Remove(legacy.Index,legacy.Length);
        var legacySecret=LegacyPasswordPattern.Match(rest);
        if(!legacySecret.Success)return false;
        password=legacySecret.Value.ToUpperInvariant();return true;
    }
}
