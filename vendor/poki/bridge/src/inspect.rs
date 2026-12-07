use serde_json::{Value,json};
use std::{path::Path,io::Read};
pub fn inspect(path:&Path)->Result<Value,Box<dyn std::error::Error>> {
 let mut z=zip::ZipArchive::new(std::fs::File::open(path)?)?;
 let mut info=None;let mut extensions=0;let mut total=0u64;
 for i in 0..z.len(){let mut e=z.by_index(i)?;total=total.checked_add(e.size()).ok_or("archive overflow")?;
  if total>4*1024*1024*1024u64{return Err("archive too large".into())}
  let name=e.name().replace('\\',"/");
  if e.enclosed_name().is_none()||name.split('/').any(|s|s=="..")||name.contains(':'){return Err("unsafe archive path".into())}
  if name.ends_with(".appex/Info.plist"){extensions+=1;}
  let parts:Vec<_>=name.split('/').collect();
  if parts.len()==3&&parts[0]=="Payload"&&parts[1].ends_with(".app")&&parts[2]=="Info.plist"{
   if info.is_some(){return Err("multiple root applications".into())}
   if e.size()>4*1024*1024{return Err("Info.plist too large".into())}
   let mut bytes=Vec::new();e.read_to_end(&mut bytes)?;
   info=Some(plist::Value::from_reader(std::io::Cursor::new(bytes))?);
  }
 }
 let value=info.ok_or("missing Info.plist")?;let d=value.as_dictionary().ok_or("invalid Info.plist")?;
 let get=|k:&str|d.get(k).and_then(plist::Value::as_string).unwrap_or("").to_string();
 let id=get("CFBundleIdentifier");if id.is_empty(){return Err("missing Bundle ID".into())}
 Ok(json!({"name":d.get("CFBundleDisplayName").or_else(||d.get("CFBundleName")).and_then(plist::Value::as_string).unwrap_or(&id),"bundle_id":id,"version":get("CFBundleShortVersionString"),"minimum_os":get("MinimumOSVersion"),"extensions":extensions}))
}
#[cfg(test)] mod tests {
 #[test] fn rejects_non_zip(){assert!(super::inspect(std::path::Path::new("Cargo.toml")).is_err());}
}
