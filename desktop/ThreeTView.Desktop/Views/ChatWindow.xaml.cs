using System.Windows;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public partial class ChatWindow:Window {
    public ChatWindow(ChatViewModel model){InitializeComponent();DataContext=model;Activated+=(_,_)=>ChatContent.MarkViewed();}
}
