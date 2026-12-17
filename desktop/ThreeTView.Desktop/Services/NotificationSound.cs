using System.Media;
namespace ThreeTView.Desktop.Services;
public static class NotificationSound {
    public static void Play(){
        try{SystemSounds.Asterisk.Play();}catch(InvalidOperationException){}
    }
}
