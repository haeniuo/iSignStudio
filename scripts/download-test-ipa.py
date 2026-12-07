import urllib.request,hashlib,pathlib
url="https://github.com/JosssphZhou/poki/releases/download/app-0.4.2-beta.2/Poki-external-0.4.2-1515.ipa"
p=pathlib.Path("artifacts/Poki-external-0.4.2-1515.ipa");p.parent.mkdir(exist_ok=True)
with urllib.request.urlopen(url,timeout=120) as response,p.open("wb") as output:
 while block:=response.read(1024*1024):output.write(block)
assert p.stat().st_size==48848716
assert hashlib.file_digest(p.open("rb"),"sha256").hexdigest()=="aac44b6f2de0a35f90e79568ebe3830dee419747def8733907bd547dbb7b46a4"
print("Official IPA download verified: 48848716 bytes; SHA-256 matches release")
