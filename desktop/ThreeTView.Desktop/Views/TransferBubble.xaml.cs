using System.Windows;
using System.Windows.Controls;
using ThreeTView.Desktop.ViewModels;

namespace ThreeTView.Desktop.Views;

public partial class TransferBubble : UserControl {
    public event RoutedEventHandler? ReceiveRequested;
    public event RoutedEventHandler? FolderRequested;
    public TransferBubble()=>InitializeComponent();
    private void AcceptClicked(object sender,RoutedEventArgs e){
        if(DataContext is not TransferCard {AwaitingAccept:true} card)return;
        if(ReceiveRequested is {} handler)handler(this,e);
        else if(card.AcceptCommand?.CanExecute(null)==true)card.AcceptCommand.Execute(null);
    }
    private void FolderClicked(object sender,RoutedEventArgs e){
        if(DataContext is not TransferCard {Done:true} card)return;
        if(FolderRequested is {} handler)handler(this,e);
        else if(card.OpenFolderCommand?.CanExecute(null)==true)card.OpenFolderCommand.Execute(null);
    }
}
