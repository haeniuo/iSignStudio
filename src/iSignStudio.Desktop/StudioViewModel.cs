using System.ComponentModel;
using System.Runtime.CompilerServices;
namespace iSignStudio.Desktop;
public sealed class StudioViewModel:INotifyPropertyChanged {
 public event PropertyChangedEventHandler? PropertyChanged;
 string ipa="",status="就绪",output="",details="",autoRenewStatus="自动续签已关闭";
 string accountStatus="正在读取本机登录",accountDetail="";
 bool busy;double progress;
 DeviceRow[] devices=[]; RenewalRecord[] renewals=[]; PortalDevice[] portalDevices=[];
 DeviceRow? selectedDevice; RenewalRecord? selectedRenewal;
 void Set<T>(ref T field,T value,[CallerMemberName]string? name=null){field=value;PropertyChanged?.Invoke(this,new(name));}
 public string Ipa{get=>ipa;set=>Set(ref ipa,value);}
 public DeviceRow[] Devices{get=>devices;set=>Set(ref devices,value);}
 public PortalDevice[] PortalDevices{get=>portalDevices;set=>Set(ref portalDevices,value);}
 public DeviceRow? SelectedDevice{get=>selectedDevice;set=>Set(ref selectedDevice,value);}
 public RenewalRecord[] Renewals{get=>renewals;set=>Set(ref renewals,value);}
 public RenewalRecord? SelectedRenewal{get=>selectedRenewal;set=>Set(ref selectedRenewal,value);}
 public string AutoRenewStatus{get=>autoRenewStatus;set=>Set(ref autoRenewStatus,value);}
 public string AccountStatus{get=>accountStatus;set=>Set(ref accountStatus,value);}
 public string AccountDetail{get=>accountDetail;set=>Set(ref accountDetail,value);}
 public string Status{get=>status;set=>Set(ref status,value);}public string Output{get=>output;set=>Set(ref output,value);}
 public string IpaDetails{get=>details;set=>Set(ref details,value);}public bool Busy{get=>busy;set=>Set(ref busy,value);}public double Progress{get=>progress;set=>Set(ref progress,value);}
}
