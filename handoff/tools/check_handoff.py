"""Offline handoff acceptance checks, Python 3.10+. No game runtime or network required."""
import argparse
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / 'fixtures'
EXPECTED = {
    'boundary': (90, 'score', 'B', [0, 1]),
    'timeout': (100, 'time', None, [0, 0]),
    'joint': (30, 'score', None, [1, 1]),
    'last-tick': (90, 'score', 'B', [0, 1])
}


def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def check(value, msg):
    if not value:
        raise ValueError(msg)


def digest(row):
    data = json.dumps(row, ensure_ascii=True, separators=(',', ':')).encode('ascii')
    return hashlib.sha256(data).hexdigest()


def trace(d):
    """Oracle for the four marker-v1 fixtures only. Positions are integer board coordinates."""
    m = d['marker']
    c = m['change']
    units = sorted(d['units'], key=lambda u: u['id'])
    check([u['id'] for u in units] == ['A1', 'B1'], 'Unexpected unit IDs')
    check([u['team'] for u in units] == ['A', 'B'], 'Unexpected team IDs')
    check([u['layer'] for u in units] == ['ground', 'air'], 'Unexpected layers')
    check([u['y'] for u in units] == [0, 10], 'Unexpected heights')
    check(all(u['z'] == m['z'] for u in units), 'Expected a single lane')
    limit = d['timeLimitSeconds'] * d['tickHz']
    schedule = {v['unitId']: v['tick'] for v in c['deliveries']}
    check(set(schedule) == {'A1', 'B1'} and all(c['tick'] <= t <= limit for t in schedule.values()), 'Bad schedule')
    pos = [u['x'] for u in units]
    for t in range(limit + 1):
        actual = c['x'] if t >= c['tick'] else m['x']
        pending, rows = [], []
        for i, u in enumerate(units):
            due = schedule[u['id']]
            known, created, received = (c['x'], c['tick'], due) if t >= due else (m['x'], 0, 0)
            if c['tick'] <= t < due:
                pending.append([due, u['id'], c['tick'], c['x']])
            bound = d['map']['groundMaxX'] if i == 0 else d['map']['maxX']
            step = (known > pos[i]) - (known < pos[i])
            if not t:
                mode = 'ready'
            elif not step:
                mode = 'hold'
            elif not 0 <= pos[i] + step <= bound:
                mode = 'boundary'
            else:
                pos[i] += step
                mode = 'move'
            rows.append([u['id'], pos[i], u['y'], u['z'], known, created, received, mode])
        scores = [int(t > 0 and p == actual) for p in pos]
        reason = 'score' if max(scores) else 'time' if t == limit else None
        winner = 'A' if scores[0] > scores[1] else 'B' if scores[1] > scores[0] else None
        row = [t, actual, rows, sorted(pending), scores, reason, winner]
        yield {'tick': t, 'state': row, 'sha256': digest(row)}
        if reason:
            return


def compare(path, expected):
    data = path.read_text(encoding='utf-8-sig').splitlines()
    check(len(data) == len(expected), f'{path}: expected {len(expected)} lines, got {len(data)}')
    for i, (line, want) in enumerate(zip(data, expected)):
        got = json.loads(line)
        check(got == want and digest(got['state']) == want['sha256'],
              f'{path}: first mismatch tick {i}\nexpected {want}\nactual   {got}')


def validate_llm():
    request = load(DATA / 'llm/placement.input.json')
    allowed = {r['unitId']: r['allowedSlots'] for r in request['units']}
    choices = load(DATA / 'llm/phase.input.json')['allowedChoices']

    def classify(k, r):
        if k == 'phase':
            return 'OK' if set(r) == {'choice'} and r['choice'] in choices else 'BAD_SHAPE'
        if set(r) != {'assignments'} or not isinstance(r['assignments'], list) or not 1 <= len(r['assignments']) <= 256:
            return 'BAD_SHAPE'
        items = r['assignments']
        if any(set(x) != {'unitId', 'slotId'} for x in items):
            return 'BAD_SHAPE'
        ids, slots = [x['unitId'] for x in items], [x['slotId'] for x in items]
        if set(ids) - set(allowed):
            return 'UNIT_UNKNOWN'
        if len(ids) != len(set(ids)):
            return 'UNIT_DUPLICATE'
        if set(allowed) - set(ids):
            return 'UNIT_MISSING'
        if any(s not in allowed[u] for u, s in zip(ids, slots)):
            return 'SLOT_DENIED'
        return 'SLOT_DUPLICATE' if len(slots) != len(set(slots)) else 'OK'

    cases = load(DATA / 'llm/cases.json')
    for v in cases:
        check(classify(v['kind'], v['reply']) == v['expect'], v['name'])
    print('LLM examples:', len(cases), 'OK (offline)')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--actual-dir', type=Path, help='Directory of four CLI traces named <scenarioId>.ndjson')
    args = parser.parse_args()
    check(hashlib.sha256((ROOT/'01_Requirements_v0.2.md').read_bytes().replace(b'\r\n',b'\n')).hexdigest()
          == '180b8e982fd348bbdb61e41dbf1ba8cd6c802b84e3b2ca7c1318b28014af54ab', 'Requirements snapshot changed')
    for name, result in EXPECTED.items():
        d = load(DATA / 'p0' / (name + '.json'))
        check(d['scenarioId'] == name, 'Wrong fixture')
        exp = list(trace(d))
        f = exp[-1]['state']
        check((f[0], f[5], f[6], f[4]) == result, 'Unexpected outcome: ' + name)
        if name == 'boundary':
            for t, a, b, belief in [(19,19,19,60),(20,20,20,60),(40,40,40,60),(41,40,41,60),
                                    (60,40,60,60),(70,40,60,60),(71,40,61,80),(90,40,80,80)]:
                aa, bb = exp[t]['state'][2]
                check((aa[1], bb[1], bb[4]) == (a,b,belief), 'Unexpected checkpoint: ' + str(t))
        compare(DATA / 'p0' / (name + '.ndjson'), exp)
        if args.actual_dir:
            compare(args.actual_dir / (name + '.ndjson'), exp)
        print(name, len(exp), 'states OK', f[5], f[6], exp[-1]['sha256'])
    validate_llm()
    print('Compared CLI outputs.' if args.actual_dir else 'Fixtures only. No application executed.')


if __name__ == '__main__':
    main()
