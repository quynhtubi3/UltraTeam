param([ValidateSet('Static','WindowDrag','DocumentScroll','Animation')][string]$Workload='Static',[ValidateRange(10,240)][int]$Seconds=60)
$ErrorActionPreference='Stop'
if($Workload -eq 'Static'){Write-Host 'Leave the HOST desktop unchanged; viewer is on the other computer.';Start-Sleep -Seconds $Seconds;return}
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class NovaLanFixture {
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint message,IntPtr wp,IntPtr lp);
}
'@
$form=New-Object Windows.Forms.Form;$form.Text='ThreeTView LOCAL LAN workload fixture';$form.Width=700;$form.Height=450
$text=New-Object Windows.Forms.RichTextBox;$text.Dock='Fill';$text.ReadOnly=$true
$text.Text=(1..1500|ForEach-Object{"ThreeTView desktop text line $_ : ABC abc 0123456789. Controlled local document scrolling."}) -join "`r`n"
if($Workload -eq 'Animation'){
    # Large, fast-changing dirty regions; the incremental readback must fall back
    # to full-frame copies instead of under-reporting changed pixels.
    $canvas=New-Object Windows.Forms.Panel;$canvas.Dock='Fill'
    $canvas.Add_Paint({
        param($sender,$eventArgs)
        $g=$eventArgs.Graphics
        $g.Clear([Drawing.Color]::FromArgb(24,24,32))
        for($i=0;$i -lt 90;$i++){
            $x=[int](($i*37+$script:step*7)%1250);$y=[int](($i*53+$script:step*11)%700)
            $g.FillRectangle([Drawing.Brushes]::Orange,$x,$y,180,24)
        }
        $g.FillEllipse([Drawing.Brushes]::Cyan,[int](600+500*[Math]::Sin($script:step/12.0)),[int](300+250*[Math]::Cos($script:step/9.0)),220,220)
    })
    $form.Width=1300;$form.Height=760;$form.Controls.Add($canvas)
}else{$form.Controls.Add($text)}
try{
    $form.Show();$clock=[Diagnostics.Stopwatch]::StartNew();$step=0
    while(!$form.IsDisposed -and $clock.Elapsed.TotalSeconds -lt $Seconds){
        [Windows.Forms.Application]::DoEvents()
        if($Workload -eq 'WindowDrag'){[void][NovaLanFixture]::SetWindowPos($form.Handle,[IntPtr]::Zero,(30+[int](150*(1+[Math]::Sin($step/15.0)))),50,700,450,0x14)}
        elseif($Workload -eq 'DocumentScroll'){[void][NovaLanFixture]::PostMessage($text.Handle,0x115,[IntPtr]1,[IntPtr]::Zero)}
        else{$canvas.Invalidate()}
        ++$step;Start-Sleep -Milliseconds 33
    }
}finally{$form.Dispose()}
# Local window messages only. No SendInput, remote input channel, or synthetic video.
