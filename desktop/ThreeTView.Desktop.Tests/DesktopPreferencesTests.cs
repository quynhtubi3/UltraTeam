using System.IO;
using System.Text;
using System.Windows;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;
using Xunit;
namespace ThreeTView.Desktop.Tests;
public sealed class DesktopPreferencesTests {
    [Theory]
    [InlineData(false,false,true)] [InlineData(true,false,false)] [InlineData(false,true,false)]
    public void IdleCollapseDoesNotInterruptInteractionOrDraft(bool interacting,bool draft,bool expected){
        Assert.True(DockPreferences.Load(null).Pinned);
        Assert.Equal(expected,new DockPreferences{Pinned=false}.ShouldCollapse(TimeSpan.FromSeconds(21),true,interacting,draft));
        Assert.False(new DockPreferences().ShouldCollapse(TimeSpan.FromSeconds(19),true,false,false));
        Assert.False(new DockPreferences{AutoCollapse=false}.ShouldCollapse(TimeSpan.FromHours(1),true,false,false));
    }
    [Theory]
    [InlineData("left",-1920)] [InlineData("right",-290)] [InlineData("free",-1105)]
    public void FloatingBoundsUseMonitorWorkAreaRatherThanViewer(string edge,double expectedX){
        var work=new Rect(-1920,-100,1920,1040);var result=DockPlacement.Floating(work,new Size(290,380),.5,.5,edge);
        Assert.Equal(expectedX,result.X);Assert.True(work.Contains(result));
        Assert.True(work.Contains(DockPlacement.Floating(work,new Size(10000,10000),double.NaN,double.PositiveInfinity,edge)));
    }
    [Fact] public void DockSettingsRoundTripAndRejectMalformedValues(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-dock-fixture-"+Guid.NewGuid().ToString("N"));
        var settings=new DockPreferences{MonitorX=-1600,MonitorY=400,X=.25,Y=.75,Edge="left",Topmost=false,AutoCollapse=false,Expanded=true,Height=470};
        settings.Save(root);Assert.Equal(settings,DockPreferences.Load(root));
        Assert.Equal(1,(settings with{X=double.NaN}).Normalize().X);
        File.WriteAllText(Path.Combine(root,"dock-ui.json"),"broken");Assert.Equal(new DockPreferences(),DockPreferences.Load(root));
    }
    [Fact] public void PartnersAreDpapiProtectedBoundedAndCanBeDeleted(){
        var root=Path.Combine(Path.GetTempPath(),"3TView-partner-fixture-"+Guid.NewGuid().ToString("N"));var directory=new LocalStore(root);var partners=new PartnerStore(directory);
        partners.Connected("12345678");partners.Connected("87654321");partners.Connected("12345678");
        Assert.Equal("12345678",partners.Load()[0].Id);Assert.Equal(2,partners.Load().Count);
        Assert.DoesNotContain("12345678",Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root,"partners.dpapi"))));
        partners.Connected("../private");Assert.Equal(2,partners.Load().Count);
        for(int i=0;i<105;i++)partners.Connected((20000000+i).ToString());Assert.Equal(10,partners.Load().Count);
        partners.Remove("20000104");Assert.DoesNotContain(partners.Load(),p=>p.Id=="20000104");partners.Clear();Assert.Empty(partners.Load());
        File.WriteAllBytes(Path.Combine(root,"partners.dpapi"),[1,2,3]);Assert.Empty(partners.Load());
    }
    [Fact] public void PublicAliasReplacesLegacyHistoryForTheSameMachine(){
        var profile=Path.Combine(Path.GetTempPath(),"3TView-partner-alias-"+Guid.NewGuid().ToString("N"));var partners=new PartnerStore(new LocalStore(profile));
        var device=new string('A',24);partners.Connected(device);partners.Connected("12345678",device);
        var entry=Assert.Single(partners.Load());Assert.Equal("12345678",entry.Id);Assert.Equal(device,entry.DeviceId);
        Assert.Equal("1234 5678",entry.DisplayId);Assert.Equal("Vừa xong",entry.RelativeTime);
        partners.Connected(device,device);entry=Assert.Single(partners.Load());Assert.Equal("12345678",entry.Id);
        partners.UpdateName("12345678","DESKTOP-FIXTURE");var named=Assert.Single(partners.Load());Assert.Equal("DESKTOP-FIXTURE",named.DisplayName);Assert.Equal(entry.LastConnected,named.LastConnected);
        partners.UpdateName("12345678","BAD\nNAME");Assert.Equal("DESKTOP-FIXTURE",Assert.Single(partners.Load()).Name);
    }
}