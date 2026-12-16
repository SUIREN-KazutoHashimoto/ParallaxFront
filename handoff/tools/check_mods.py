"""Reference tests for the two bundled data packs. Not an installer or a general-purpose validator."""
from pathlib import Path
from hashlib import sha256
import argparse
import json
import re
import sys
from copy import deepcopy

ROOT = Path(__file__).resolve().parents[1]
FIX = ROOT/'fixtures/mods'


def read(path):
    return json.loads(path.read_text(encoding='utf-8'))


def content_hash(directory, files):
    records = []
    for path in sorted(['manifest.json', *files]):
        data = (directory/path).read_bytes().replace(b'\r\n', b'\n')
        records.append(path+'\t'+sha256(data).hexdigest()+'\n')
    return sha256(''.join(records).encode('ascii')).hexdigest()


def require(ok, code):
    if not ok:
        raise ValueError(code)


def resolve(catalog, profile):
    found, pending, order, keys = {}, list(profile['enabled']), [], {}
    while pending:
        edge = pending.pop(0)
        k = edge['id']
        require(k in catalog, 'MISSING')
        pack = catalog[k]
        require(pack['version'] == edge['version'], 'VERSION')
        if k in found:
            continue
        require(pack['modApi'] == 1, 'API')
        seen, paths = set(), set()
        for entry in pack['content']:
            p = entry['file']
            require(re.fullmatch(r'[a-z][a-z0-9_-]*/[a-z][a-z0-9_-]*\.json', p) and len(p)<=120, 'PATH')
            require(p not in paths, 'DUP_PATH')
            require(entry['id'] not in seen, 'DUP_ID')
            require(entry['kind'] in ['scenario','palette'], 'UNSUPPORTED_KIND')
            seen.add(entry['id'])
            paths.add(p)
            keys[k+':'+entry['id']] = entry['kind']
        found[k] = pack
        pending.extend(pack['requires'])
    while len(order) < len(found):
        ready = sorted(k for k in found if k not in order and all(d['id'] in order for d in found[k]['requires']))
        require(ready, 'CYCLE')
        order.append(ready[0])
    for kind in ['scenario','palette']:
        require(keys.get(profile[kind]) == kind, 'REFERENCE')
    return order


def lock(catalog, profile):
    packs = []
    for k in resolve(catalog, profile):
        pack = catalog[k]
        paths = [e['file'] for e in pack['content']]
        h = content_hash(ROOT/'mods'/k, paths)
        packs.append({'id':k,'version':pack['version'],'sha256':h})
    return {'lockVersion':1, 'packs':packs, 'scenario':profile['scenario'], 'palette':profile['palette']}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--actual-lock', type=Path)
    parser.add_argument('--actual-trace', type=Path)
    args = parser.parse_args()
    if bool(args.actual_lock) != bool(args.actual_trace):
        parser.error('Provide both --actual-lock and --actual-trace')
    catalog = {k: read(ROOT/'mods'/k/'manifest.json') for k in ['example.latebell', 'pf.base']}
    for name in ['boundary', 'late-bell']:
        profile = read(ROOT/'profiles'/(name+'.json'))
        expected = read(FIX/(name+'.lock.json'))
        require(lock(catalog,profile) == lock(dict(reversed(list(catalog.items()))),profile) == expected, 'LOCK_HASH')
    cases = read(FIX/'cases.json')
    for test in cases:
        model = deepcopy({'catalog':catalog,'profile':profile})
        change = test['path']
        node = model
        for item in change[:-1]:
            node = node[item]
        node[change[-1]] = test['value']
        result = 'OK'
        try:
            resolve(**model)
        except ValueError as exc:
            result = str(exc)
        require(result == test['expect'], 'Unexpected result '+test['expect']+': '+result)
    sys.dont_write_bytecode = True
    from check_handoff import trace, compare
    scenario = read(ROOT/'mods/example.latebell/scenarios/late-bell.json')
    states = list(trace(scenario))
    require(states[-1]['state'][0] == 100 and states[-1]['state'][5:] == ['score','B'], 'MOD_OUTCOME')
    compare(FIX/'late-bell.ndjson', states)
    require(read(ROOT/'mods/pf.base/scenarios/boundary.json') == read(ROOT/'fixtures/p0/boundary.json'), 'BASE_DRIFT')
    print('MOD examples OK: 2 locks,',len(cases),'negative cases,',len(states),'states.')
    if args.actual_lock:
        require(json.loads(args.actual_lock.read_text(encoding='utf-8-sig')) == read(FIX/'late-bell.lock.json'), 'CLI_LOCK_HASH')
        compare(args.actual_trace, states)
        print('Compared provided lock and trace.')
    else:
        print('Offline examples only. No application executed.')


if __name__=='__main__':
    main()
