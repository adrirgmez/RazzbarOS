"""Regenera blocklist.txt con los dominios de EasyList, EasyPrivacy y EasyList Spanish."""
import pathlib, re, urllib.request

LISTS = ['https://easylist.to/easylist/easylist.txt', 'https://easylist.to/easylist/easyprivacy.txt',
         'https://easylist-downloads.adblockplus.org/easylistspanish.txt']
RULE = re.compile(r'^(@@)?\|\|([a-z0-9-]+(?:\.[a-z0-9-]+)+)\^(?:\$(?:third-party|script|xmlhttprequest|image|subdocument|,)+)?$')

block, allow = set(), set()
for url in LISTS:
    request = urllib.request.Request(url, headers={'User-Agent': 'blocklist-builder/1.0'})
    for line in urllib.request.urlopen(request).read().decode('utf-8').splitlines():
        if m := RULE.match(line.strip()):
            (allow if m[1] else block).add(m[2])
block -= allow
# A listed parent domain already covers its subdomains.
parents = lambda d: ('.'.join(d.split('.')[i:]) for i in range(1, d.count('.')))
block = sorted(d for d in block if not any(p in block for p in parents(d)))
assert len(block) > 10000, 'las listas han cambiado de formato'
header = ('# Dominios de anuncios y rastreadores extraidos de EasyList, EasyPrivacy y EasyList Spanish\n'
          '# (https://easylist.to, The EasyList authors), licencia CC BY-SA 3.0. Generado con scripts/actualizar-lista.py\n')
pathlib.Path(__file__).parent.parent.joinpath('blocklist.txt').write_text(header + '\n'.join(block) + '\n', encoding='utf-8', newline='\n')
print(len(block), 'dominios')
