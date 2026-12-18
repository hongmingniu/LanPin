"""Reassemble an audited release ZIP using unchanged compressed entries from an earlier release."""
from pathlib import Path
import gzip,hashlib,json,struct,sys

def digest(path):
 h=hashlib.sha256()
 with path.open('rb') as f:
  while data:=f.read(1024*1024):h.update(data)
 return h.hexdigest()

def apply(base,patch,target):
 base,patch,target=map(Path,(base,patch,target))
 if target.exists():raise ValueError('Target already exists')
 with gzip.open(patch,'rb') as f:
  size=struct.unpack('<I',f.read(4))[0]
  if size>4*1024*1024:raise ValueError('Invalid metadata size')
  meta=json.loads(f.read(size));literal=f.read()
 if digest(base)!=meta['baseSha256']:raise ValueError('Base release hash mismatch')
 with base.open('rb') as source,target.open('xb') as out:
  for kind,offset,length in meta['segments']:
   if offset<0 or length<0:raise ValueError('Invalid segment')
   if kind=='copy':source.seek(offset);data=source.read(length)
   elif kind=='literal':data=literal[offset:offset+length]
   else:raise ValueError('Unknown segment')
   if len(data)!=length:raise ValueError('Truncated segment')
   out.write(data)
 if target.stat().st_size!=meta['size'] or digest(target)!=meta['sha256']:raise ValueError('Reconstructed release hash mismatch')
 print(meta['sha256']+'  '+target.name)

if __name__=='__main__':apply(*sys.argv[1:])
