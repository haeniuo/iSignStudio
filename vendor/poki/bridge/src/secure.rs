// Windows Credential Manager; chunk values to stay below native blob limits.
#[cfg(windows)]
pub struct WindowsVault;
#[cfg(windows)]
impl poki_setup_core::vault::Vault for WindowsVault {
 fn get(&self, name:&str)->poki_setup_core::Result<Option<Vec<u8>>> {
  use base64::Engine;
  let entry=|suffix:&str| keyring::Entry::new("iSignStudio", &format!("{name}.{suffix}")).map_err(|_|poki_setup_core::Error::msg("凭据管理器不可用"));
  let meta=match entry("count")?.get_password(){Ok(v)=>v,Err(keyring::Error::NoEntry)=>return Ok(None),Err(_)=>return Err(poki_setup_core::Error::msg("无法读取安全凭据"))};
  let n:usize=meta.parse().map_err(|_|poki_setup_core::Error::msg("安全凭据损坏"))?;
  if n>1024{return Err(poki_setup_core::Error::msg("安全凭据过大"))}
  let mut s=String::new();for i in 0..n{s.push_str(&entry(&i.to_string())?.get_password().map_err(|_|poki_setup_core::Error::msg("安全凭据不完整"))?)}
  base64::engine::general_purpose::STANDARD.decode(s).map(Some).map_err(|_|poki_setup_core::Error::msg("安全凭据损坏"))
 }
 fn set(&self,name:&str,value:&[u8])->poki_setup_core::Result<()> {
  use base64::Engine;
  self.delete(name)?;
  let s=base64::engine::general_purpose::STANDARD.encode(value);
  for (i,c) in s.as_bytes().chunks(1000).enumerate(){keyring::Entry::new("iSignStudio", &format!("{name}.{i}")).and_then(|e|e.set_password(std::str::from_utf8(c).unwrap())).map_err(|_|poki_setup_core::Error::msg("无法保存安全凭据"))?;}
  keyring::Entry::new("iSignStudio", &format!("{name}.count")).and_then(|e|e.set_password(&s.len().div_ceil(1000).to_string())).map_err(|_|poki_setup_core::Error::msg("无法保存安全凭据索引"))
 }
 fn delete(&self,name:&str)->poki_setup_core::Result<()> {
  let e=keyring::Entry::new("iSignStudio", &format!("{name}.count")).map_err(|_|poki_setup_core::Error::msg("凭据管理器不可用"))?;
  if let Ok(s)=e.get_password(){if let Ok(n)=s.parse::<usize>(){for i in 0..n.min(1024){let _=keyring::Entry::new("iSignStudio", &format!("{name}.{i}")).and_then(|e|e.delete_credential());}}}
  match e.delete_credential(){Ok(())|Err(keyring::Error::NoEntry)=>Ok(()),Err(_)=>Err(poki_setup_core::Error::msg("无法删除安全凭据"))}
 }
}

#[cfg(not(windows))]
#[derive(Default)]
pub struct Memory(std::sync::Mutex<std::collections::HashMap<String,Vec<u8>>>);
#[cfg(not(windows))]
impl poki_setup_core::vault::Vault for Memory {
 fn get(&self,n:&str)->poki_setup_core::Result<Option<Vec<u8>>>{Ok(self.0.lock().unwrap().get(n).cloned())}
 fn set(&self,n:&str,v:&[u8])->poki_setup_core::Result<()>{self.0.lock().unwrap().insert(n.into(),v.into());Ok(())}
 fn delete(&self,n:&str)->poki_setup_core::Result<()>{self.0.lock().unwrap().remove(n);Ok(())}
}
