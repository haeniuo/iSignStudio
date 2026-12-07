//! Prepares standard iOS bundles without the Poki-specific identity or entitlements.
use super::{Bundle, Unpacked, profile, read_info, write_info};
use crate::{Error, Reporter, Result};
use apple_codesign::MachFile;
use plist::{Dictionary, Value};
use std::{collections::HashSet, fs, path::Path};

const APP_IDENTIFIER: &str = "application-identifier";
const TEAM_IDENTIFIER: &str = "com.apple.developer.team-identifier";
const KEYCHAIN_GROUPS: &str = "keychain-access-groups";
const DEBUGGING: &str = "get-task-allow";

pub fn prepare(ipa: &Path, reporter: &Reporter) -> Result<Unpacked> {
    reporter.step("release", "Checking the iOS app archive");
    let work = tempfile::Builder::new().prefix("isign-ipa-").tempdir()?;
    extract(ipa, work.path())?;
    let apps = fs::read_dir(work.path().join("Payload"))?
        .collect::<std::io::Result<Vec<_>>>()?;
    let mut apps = apps.into_iter().map(|entry| entry.path())
        .filter(|path| path.is_dir() && path.extension().is_some_and(|ext| ext == "app"));
    let app_dir = apps.next().ok_or(Error::IpaUnsupported("The IPA has no iOS application."))?;
    if apps.next().is_some() { return Err(Error::IpaUnsupported("The IPA contains multiple applications.")); }

    let info = read_info(&app_dir)?;
    let base = property(&info, "CFBundleIdentifier")?;
    let version = property(&info, "CFBundleShortVersionString")?.to_owned();
    let build = property(&info, "CFBundleVersion")?.to_owned();
    let mut paths = vec![app_dir.clone()];
    for entry in walkdir::WalkDir::new(&app_dir).min_depth(1).sort_by_file_name() {
        let entry = entry.map_err(|e| Error::Sign(e.to_string()))?;
        if !entry.file_type().is_dir() { continue; }
        let path = entry.path();
        match path.extension().and_then(|value| value.to_str()) {
            Some("app") => return Err(Error::IpaUnsupported("This IPA includes a Watch app, App Clip or other nested app.")),
            Some("appex") if path.parent() == Some(app_dir.join("PlugIns").as_path()) => paths.push(path.to_path_buf()),
            Some("appex") => return Err(Error::IpaUnsupported("The extension is outside the supported PlugIns directory.")),
            _ => {}
        }
    }

    let mut bundles = Vec::with_capacity(paths.len());
    let mut ids = HashSet::new();
    for path in paths {
        let info = read_info(&path)?;
        let id = property(&info, "CFBundleIdentifier")?.to_owned();
        if !(valid_id(&id) && ids.insert(id.to_ascii_lowercase())) ||
            (path != app_dir && !id.strip_prefix(base).is_some_and(|suffix| suffix.starts_with('.'))) {
            return Err(Error::IpaUnsupported("An app or extension has an invalid, duplicate or unrelated bundle identifier."));
        }
        if info.get("CFBundleSupportedPlatforms").is_some_and(|platforms| {
            !platforms.as_array().is_some_and(|entries| entries.iter().any(|platform| platform.as_string() == Some("iPhoneOS")))
        }) {
            return Err(Error::IpaUnsupported("The IPA was built for another platform, such as the iOS Simulator."));
        }
        let executable = property(&info, "CFBundleExecutable")?;
        if executable.contains(['/', '\\', ':']) || matches!(executable, "." | "..") {
            return Err(Error::IpaUnsupported("Invalid bundle executable name."));
        }
        let requested = executable_entitlements(&fs::read(path.join(executable))?)?;
        check_keychain_groups(&id, &requested)?;
        let rel = path.strip_prefix(&app_dir).expect("bundle below app").to_string_lossy().replace('\\', "/");
        let name = info.get("CFBundleDisplayName").or_else(|| info.get("CFBundleName"))
            .and_then(Value::as_string).unwrap_or(&id).to_owned();
        bundles.push(Bundle { rel, path, name, old_id: id.clone(), new_id: id, requested });
    }
    Ok(Unpacked { work, app_dir, bundles, app_group: String::new(), version, build, dropped_extensions: vec![] })
}

pub fn bind_team(app: &mut Unpacked, team: &str) -> Result<()> {
    if team.is_empty() || !team.bytes().all(|character| character.is_ascii_alphanumeric()) {
        return Err(Error::IpaUnsupported("The team identifier is invalid."));
    }
    let old_base = app.bundles[0].old_id.clone();
    let marker = format!(".isign-{team}");
    let new_base = if old_base.ends_with(&marker) { old_base.clone() } else { format!("{old_base}{marker}") };
    for bundle in &mut app.bundles {
        let suffix = bundle.old_id.strip_prefix(&old_base).expect("validated extension identifier");
        bundle.new_id = format!("{new_base}{suffix}");
        if bundle.new_id.len() > 155 {
            return Err(Error::IpaUnsupported("The app or extension identifier is too long after adding the signing team suffix."));
        }
        let mut info = read_info(&bundle.path)?;
        info.insert("CFBundleIdentifier".into(), bundle.new_id.clone().into());
        if let Some(Value::Array(ids)) = info.get_mut("BGTaskSchedulerPermittedIdentifiers") {
            for id in ids {
                if let Some(suffix) = id.as_string().and_then(|id| id.strip_prefix(&bundle.old_id))
                    .filter(|suffix| suffix.is_empty() || suffix.starts_with('.')) {
                    *id = format!("{}{suffix}", bundle.new_id).into();
                }
            }
        }
        write_info(&bundle.path, &info)?;
    }
    Ok(())
}

pub(crate) fn app_id_description(bundle: &Bundle) -> String {
    fn words(value: &str) -> impl Iterator<Item = &str> {
        value.split(|character: char| !character.is_ascii_alphanumeric())
            .filter(|word| !word.is_empty())
    }

    // Apple's registration label only accepts letters, digits and spaces. The Bundle ID
    // still needs its original dots and hyphens and is sent in the separate identifier field.
    let mut label = words(&bundle.name).collect::<Vec<_>>().join(" ");
    if label.is_empty() {
        let id_suffix = bundle.old_id.rsplit('.').next().unwrap_or_default();
        label = words(id_suffix).collect::<Vec<_>>().join(" ");
    }
    let mut description = format!("iSign {label}");
    description.truncate(description.len().min(45));
    description.truncate(description.trim_end().len());
    description
}

pub(super) fn checked_entitlements(bundle: &Bundle, profile: &profile::Profile) -> Result<Dictionary> {
    if profile.expires_at <= crate::keeper::now() ||
        profile.app_id.split_once('.').map(|(_, id)| id) != Some(bundle.new_id.as_str()) {
        return Err(Error::Sign("Apple did not return a valid profile for this app identifier.".into()));
    }
    let mut result = Dictionary::new();
    result.insert(APP_IDENTIFIER.into(), profile.app_id.clone().into());
    if let Some(team) = profile.entitlements.get(TEAM_IDENTIFIER) {
        result.insert(TEAM_IDENTIFIER.into(), team.clone());
    }
    if let Some(groups) = profile.entitlements.get(KEYCHAIN_GROUPS).and_then(Value::as_array) {
        if groups.iter().any(|group| group.as_string().is_some_and(|group| {
            group == profile.app_id || group.strip_suffix('*').is_some_and(|prefix| profile.app_id.starts_with(prefix))
        })) {
            result.insert(KEYCHAIN_GROUPS.into(), vec![Value::from(profile.app_id.clone())].into());
        }
    }
    if bundle.requested.contains_key(KEYCHAIN_GROUPS) && !result.contains_key(KEYCHAIN_GROUPS) {
        // 免费/普通开发者账号拿不到自定义钥匙串组。此时应当裁剪而不是中止：
        // App 会退回以自身 application-identifier 作为默认访问组，登录态仍然可用。
        eprintln!("isign: 账号未提供 {KEYCHAIN_GROUPS}，已从签名 entitlements 中裁剪");
    }
    for (key, value) in &bundle.requested {
        if [APP_IDENTIFIER, TEAM_IDENTIFIER, KEYCHAIN_GROUPS, DEBUGGING].contains(&key.as_str()) { continue; }
        if profile.entitlements.get(key) != Some(value) {
            // 描述文件没有授予这项能力（aps-environment / associated-domains / NFC /
            // application-groups / applesignin 等都是常见情况）。裁剪后继续签名，
            // 而不是中止：App 仍能启动，只是对应功能不可用。
            eprintln!("isign: 账号未提供 {key}，已从签名 entitlements 中裁剪（{value:?}）");
            continue;
        }
        result.insert(key.clone(), value.clone());
    }
    Ok(result)
}

pub(super) fn verify_signatures(app: &Unpacked, profiles: &[(String, profile::Profile)]) -> Result<()> {
    for bundle in &app.bundles {
        let (_, profile) = profiles.iter().find(|(id, _)| id == &bundle.new_id)
            .ok_or_else(|| Error::Sign("The app or extension has no signing profile.".into()))?;
        let info = read_info(&bundle.path)?;
        let executable = property(&info, "CFBundleExecutable")?;
        let signed = executable_entitlements(&fs::read(bundle.path.join(executable))?)?;
        if signed.get(APP_IDENTIFIER).and_then(Value::as_string) != Some(profile.app_id.as_str()) {
            return Err(Error::Sign("The signed app or extension does not contain the expected identity.".into()));
        }
    }
    Ok(())
}

fn check_keychain_groups(bundle_id: &str, entitlements: &Dictionary) -> Result<()> {
    if let Some(value) = entitlements.get(KEYCHAIN_GROUPS) {
        let original = entitlements.get(APP_IDENTIFIER).and_then(Value::as_string);
        let private = value.as_array().is_some_and(|groups| groups.iter().all(|group| {
            group.as_string().is_some_and(|group| Some(group) == original &&
                group.split_once('.').map(|(_, id)| id) == Some(bundle_id))
        }));
        if !private {
            // 共享钥匙串组只能由原开发团队的描述文件授权，重签名必定拿不到。
            // 这里降级为提示：后续 checked_entitlements 会把它裁掉。
            eprintln!("isign: 原始 {KEYCHAIN_GROUPS} 含共享组，重签名后只保留自身组");
        }
    }
    Ok(())
}

fn executable_entitlements(bytes: &[u8]) -> Result<Dictionary> {
    let format_error = |_| Error::IpaUnsupported("The IPA has an unreadable iOS executable or signature.");
    let mach = MachFile::parse(bytes).map_err(format_error)?;
    let mut entitlements = None;
    for binary in mach.iter_macho().filter(|binary| binary.macho.header.cputype == 0x0100_000c) {
        // cryptid is a 32-bit integer, so a nonzero byte indicates encryption in either byte order.
        for command in &binary.macho.load_commands {
            if matches!(command.command.cmd(), 0x21 | 0x2c) &&
                binary.data.get(command.offset + 16..command.offset + 20).is_none_or(|bytes| bytes != [0; 4]) {
                return Err(Error::EncryptedIpa);
            }
        }
        let mut current = Dictionary::new();
        if let Some(sig) = binary.code_signature().map_err(format_error)? {
            if let Some(xml) = sig.entitlements().map_err(format_error)? {
                current = plist::from_bytes(xml.as_str().as_bytes())?;
            } else if let Some(der) = sig.entitlements_der().map_err(format_error)? {
                current = der.parse_der().map_err(format_error)?.into_dictionary()
                    .ok_or(Error::IpaUnsupported("Invalid DER entitlements."))?;
            }
        }
        if entitlements.as_ref().is_some_and(|prior| prior != &current) {
            return Err(Error::IpaUnsupported("The app's ARM64 slices have different entitlements."));
        }
        entitlements = Some(current);
    }
    entitlements.ok_or(Error::IpaUnsupported("The IPA does not contain an ARM64 executable for iPhone or iPad."))
}

fn property<'a>(info: &'a Dictionary, key: &str) -> Result<&'a str> {
    info.get(key).and_then(Value::as_string).filter(|value| !value.is_empty())
        .ok_or(Error::IpaUnsupported("The IPA is missing required app information."))
}

fn valid_id(id: &str) -> bool {
    id.contains('.') && id.split('.').all(|part| !part.is_empty() && part.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-'))
}

fn extract(ipa: &Path, into: &Path) -> Result<()> {
    let archive_error = |_| Error::IpaUnsupported("The IPA cannot be opened as a ZIP archive.");
    let mut zip = zip::ZipArchive::new(fs::File::open(ipa)?).map_err(archive_error)?;
    let mut size = 0u64;
    for index in 0..zip.len() {
        let mut file = zip.by_index(index).map_err(archive_error)?;
        size = size.saturating_add(file.size());
        if size > 4 * 1024 * 1024 * 1024 { return Err(Error::IpaUnsupported("The extracted IPA exceeds 4 GiB.")); }
        let name = file.name().replace('\\', "/");
        let name = name.trim_end_matches('/');
        if name.split('/').any(|part| part.is_empty() || part.ends_with([' ', '.']) || part.contains([':', '<', '>', '"', '|', '?', '*']) ||
            matches!(part.split('.').next().unwrap_or("").to_ascii_uppercase().as_str(), "CON" | "PRN" | "AUX" | "NUL" | "COM1" | "COM2" | "COM3" | "COM4" | "COM5" | "COM6" | "COM7" | "COM8" | "COM9" | "LPT1" | "LPT2" | "LPT3" | "LPT4" | "LPT5" | "LPT6" | "LPT7" | "LPT8" | "LPT9")) ||
            file.enclosed_name().is_none() || file.unix_mode().is_some_and(|mode| mode & 0o170000 == 0o120000) {
            return Err(Error::IpaUnsupported("The IPA contains an unsafe path or symbolic link."));
        }
        let path = into.join(name);
        if file.is_dir() { fs::create_dir_all(path)?; continue; }
        fs::create_dir_all(path.parent().expect("entry below root"))?;
        let mut out = fs::File::create_new(path)?;
        std::io::copy(&mut file, &mut out)?;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::Write;

    fn arm64_binary(encrypted: bool) -> Vec<u8> {
        let mut words = vec![0xfeedfacfu32, 0x0100000c, 0, 2, 0, 0, 0, 0];
        if encrypted {
            words[4] = 1;
            words[5] = 24;
            words.extend([0x2c, 24, 64, 4, 1, 0]);
        }
        words.into_iter().flat_map(u32::to_le_bytes).collect()
    }

    #[test]
    fn signs_and_repackages_a_sample_app_and_widget_offline() {
        let work = tempfile::tempdir().unwrap();
        let path = work.path().join("fixture.ipa");
        let executable = apple_codesign::macho_builder::MachOBuilder::new_aarch64(2)
            .macho_target(apple_codesign::MachoTarget {
                platform: apple_codesign::Platform::IOs,
                minimum_os_version: "18.0.0".parse().unwrap(),
                sdk_version: "18.0.0".parse().unwrap(),
            }).write_macho().unwrap();
        let mut zip = zip::ZipWriter::new(fs::File::create(&path).unwrap());
        for (folder, identifier, title) in [
            ("Payload/Fixture.app", "org.example.fixture", "Fixture v1.0 - 示例"),
            ("Payload/Fixture.app/PlugIns/Widget.appex", "org.example.fixture.widget", "小组件"),
        ] {
            let options = zip::write::SimpleFileOptions::default();
            zip.start_file(format!("{folder}/Info.plist"), options).unwrap();
            let mut info = Dictionary::new();
            for (key, value) in [("CFBundleIdentifier", identifier), ("CFBundleDisplayName", title), ("CFBundleExecutable", "Fixture"),
                ("CFBundleShortVersionString", "1.0"), ("CFBundleVersion", "1")] {
                info.insert(key.into(), value.into());
            }
            plist::to_writer_xml(&mut zip, &info).unwrap();
            zip.start_file(format!("{folder}/Fixture"), options).unwrap();
            zip.write_all(&executable).unwrap();
        }
        zip.finish().unwrap();
        let mut app = prepare(&path, &Reporter::silent()).unwrap();
        assert!(app.app_group.is_empty());
        assert_eq!(app.bundles.len(), 2);
        bind_team(&mut app, "SAMPLETEAM").unwrap();
        assert_eq!(app.bundles[0].new_id, "org.example.fixture.isign-SAMPLETEAM");
        assert_eq!(app.bundles[1].new_id, "org.example.fixture.isign-SAMPLETEAM.widget");
        assert_eq!(app_id_description(&app.bundles[0]), "iSign Fixture v1 0");
        assert_eq!(app_id_description(&app.bundles[1]), "iSign widget");
        assert_eq!(property(&read_info(&app.bundles[0].path).unwrap(), "CFBundleDisplayName").unwrap(), "Fixture v1.0 - 示例");
        assert_eq!(property(&read_info(&app.bundles[1].path).unwrap(), "CFBundleDisplayName").unwrap(), "小组件");
        assert_eq!(app.bundles[1].rel, "PlugIns/Widget.appex");
        assert_eq!(property(&read_info(&app.bundles[1].path).unwrap(), "CFBundleIdentifier").unwrap(), app.bundles[1].new_id);

        let identity = crate::apple::identity::self_signed("SAMPLETEAM").unwrap();
        let profiles = app.bundles.iter().map(|bundle| {
            let app_id = format!("SAMPLETEAM.{}", bundle.new_id);
            let mut entitlements = Dictionary::new();
            entitlements.insert(APP_IDENTIFIER.into(), app_id.clone().into());
            (bundle.new_id.clone(), profile::Profile {
                app_id, entitlements, team_id: "SAMPLETEAM".into(), uuid: String::new(), name: String::new(),
                expires_at: i64::MAX, raw: b"fixture-only-profile".to_vec(),
            })
        }).collect::<Vec<_>>();
        super::super::sign(&app, &identity, &profiles, &Reporter::silent()).unwrap();
        for bundle in &app.bundles {
            let binary = fs::read(bundle.path.join("Fixture")).unwrap();
            let signed = executable_entitlements(&binary).unwrap();
            let expected = format!("SAMPLETEAM.{}", bundle.new_id);
            assert_eq!(signed.get(APP_IDENTIFIER).and_then(Value::as_string), Some(expected.as_str()), "missing identity for {}", bundle.new_id);
        }
        let signed_ipa = work.path().join("signed-fixture.ipa");
        super::super::pack(&app, &signed_ipa).unwrap();
        let mut zip = zip::ZipArchive::new(fs::File::open(signed_ipa).unwrap()).unwrap();
        assert!(zip.by_name("Payload/Fixture.app/PlugIns/Widget.appex/embedded.mobileprovision").is_ok());
    }

    #[test]
    fn refuses_encrypted_arm64_executables() {
        assert!(matches!(executable_entitlements(&arm64_binary(true)), Err(Error::EncryptedIpa)));
    }

    #[test]
    fn trims_a_capability_missing_from_the_new_profile() {
        let mut bundle = Bundle { rel: String::new(), path: Default::default(), name: "Fixture".into(),
            old_id: "org.example.fixture".into(), new_id: "org.example.fixture.isign-TEAM".into(), requested: Dictionary::new() };
        let profile = profile::Profile { uuid: String::new(), name: String::new(), team_id: "TEAM".into(),
            app_id: format!("TEAM.{}", bundle.new_id), entitlements: Dictionary::new(), expires_at: i64::MAX, raw: vec![] };
        assert!(checked_entitlements(&bundle, &profile).is_ok());

        // 账号给不了 aps-environment：应当被裁掉，而不是让整个签名失败
        bundle.requested.insert("aps-environment".into(), "production".into());
        let trimmed = checked_entitlements(&bundle, &profile).expect("缺少能力时应裁剪而不是中止");
        assert!(!trimmed.contains_key("aps-environment"));
        assert_eq!(trimmed.get(APP_IDENTIFIER).and_then(Value::as_string), Some(profile.app_id.as_str()));

        // 钥匙串组同样只裁剪
        bundle.requested.insert(KEYCHAIN_GROUPS.into(), Value::Array(vec!["TEAM.org.example.fixture".into()]));
        let trimmed = checked_entitlements(&bundle, &profile).expect("钥匙串组缺失时也应裁剪");
        assert!(!trimmed.contains_key(KEYCHAIN_GROUPS));
    }
}
