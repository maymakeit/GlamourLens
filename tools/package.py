"""Run after dotnet build src/GlamourLens -c Release. Upload dist/latest.zip to v<AssemblyVersion>."""
import json
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
output = root / 'src/GlamourLens/bin/Release'
manifest = json.loads((output / 'GlamourLens.json').read_text(encoding='utf-8-sig'))
tag = 'v' + manifest['AssemblyVersion']
url = f"{manifest['RepoUrl']}/releases/download/{tag}/latest.zip"
dist = root / 'dist'
dist.mkdir(exist_ok=True)
with ZipFile(dist / 'latest.zip', 'w', compression=ZIP_DEFLATED) as package:
    for name in ('GlamourLens.dll', 'GlamourLens.Core.dll', 'GlamourLens.deps.json', 'GlamourLens.json'):
        package.write(output / name, name)
manifest.update(DownloadLinkInstall=url, DownloadLinkUpdate=url)
(root / 'repo.json').write_text(json.dumps([manifest], indent=2) + '\n', encoding='utf-8')
print(tag, url)
