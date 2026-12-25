"""Тимчасовий стенд: спільні функції (adb, засів даних, лічильники процесора)."""
import subprocess, time, json, re, uuid, random, datetime as dt

PKG = 'com.zarobitok.app'
ACT = PKG + '/.MainActivity'
STORE = f'/data/data/{PKG}/shared_prefs/zarobitok_shared_store.xml'


def run(*a, timeout=120, check=False):
    r = subprocess.run(a, capture_output=True, text=True, timeout=timeout)
    if check and r.returncode: raise RuntimeError(f'{a}: {r.stdout}{r.stderr}')
    return (r.stdout + r.stderr).strip()


def adb(*a, **k): return run('adb', *a, **k)
def sh(cmd, **k): return adb('shell', cmd, **k)


def install(apk, fresh=True):
    if fresh: adb('uninstall', PKG)
    out = adb('install', '-r', '-g', apk, timeout=300)
    if 'Success' not in out: raise RuntimeError('install: ' + out)
    sh(f'pm revoke {PKG} android.permission.POST_NOTIFICATIONS')


def stop(): sh(f'am force-stop {PKG}')


def z(t): return t.astimezone(dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')


def put_store(d):
    """Записати дані апки напряму у SharedPreferences (емулятор із root)."""
    j = lambda o: (o if isinstance(o, str) else json.dumps(o, ensure_ascii=False, separators=(',', ':'))) \
        .replace('&', '&amp;').replace('<', '&lt;').replace('"', '&quot;')
    body = ''.join(f'    <string name="{k}">{j(v)}</string>\n' for k, v in d.items())
    open('/tmp/store.xml', 'w').write(f"<?xml version='1.0' encoding='utf-8' standalone='yes' ?>\n<map>\n{body}</map>\n")
    stop()
    u = sh(f'stat -c %u /data/data/{PKG}')
    adb('push', '/tmp/store.xml', '/data/local/tmp/store.xml')
    sh(f'mkdir -p /data/data/{PKG}/shared_prefs && cp /data/local/tmp/store.xml {STORE} && '
       f'chown -R {u}:{u} /data/data/{PKG}/shared_prefs && chmod 771 /data/data/{PKG}/shared_prefs && chmod 660 {STORE} && '
       f'restorecon -R /data/data/{PKG}/shared_prefs')


def get_store():
    import xml.etree.ElementTree as ET
    raw = sh(f'cat {STORE}')
    out = {}
    for n in ET.fromstring(raw).iter('string'):
        t = n.text or ''
        try: out[n.get('name')] = json.loads(t)
        except ValueError: out[n.get('name')] = t
    return out


def guid(r): return str(uuid.UUID(int=r.getrandbits(128), version=4))


def dataset(shifts, per_shift, running=True, seed=1):
    """Стільки-то змін по 8 год із допзаробітком, від учора в минуле, без перетинів."""
    r = random.Random(seed); now = dt.datetime.now(dt.timezone.utc).replace(microsecond=0)
    names = ['Ред Бул', 'Доставка', 'Кава', 'Чайові', 'Снеки', 'Пакування']
    items = [{'Id': guid(r), 'Label': n, 'UnitPrice': 20 + 5 * i, 'Archived': False} for i, n in enumerate(names)]
    log, ticks = [], []
    for d in range(1, shifts + 1):
        end = now - dt.timedelta(days=d, hours=1); start = end - dt.timedelta(hours=8, minutes=30)
        log.append({'StartedAtUtc': z(start), 'EndedAtUtc': z(end), 'RatePerHour': 120, 'Earned': 960.0, 'BreakMinutes': 30, 'Rules': None, 'Duration': '08:30:00'})
        for k in range(per_shift):
            it = items[r.randrange(6)]
            ticks.append({'Id': guid(r), 'ItemId': it['Id'], 'AtUtc': z(end - dt.timedelta(minutes=5 + 7 * k)), 'Delta': 1, 'UnitPrice': it['UnitPrice']})
    st = {'RatePerHour': 120, 'Currency': '₴', 'UnpaidBreakMinutes': 0, 'PlannedHours': 24, 'MonthlyGoal': 25000, 'TaxPercent': 5,
          'WeekendRate': 150, 'NightRate': 180, 'Theme': 'dark', 'Language': 'uk'}
    if running: st['StartedAtUtc'] = z(now - dt.timedelta(minutes=17))
    side = [{'Id': guid(r), 'Date': (now - dt.timedelta(days=9 * k)).strftime('%Y-%m-%d'), 'Title': 'Доставка', 'Hours': 4, 'RatePerHour': 150} for k in range(max(1, shifts // 20))]
    return {'shift_state_json': st, 'shift_log_json': log, 'extra_items_json': items, 'extra_ticks_json': ticks, 'side_jobs_json': side}


def pid():
    p = sh(f'pidof {PKG}').split()
    return p[0] if p else None


def cpu():
    """(мс процесора всіх потоків, мс головного потоку) від старту процесу."""
    p = pid()
    if not p: return (0.0, 0.0)
    a = sh(f'cat /proc/{p}/stat; cat /proc/{p}/schedstat').splitlines()
    f = a[0].rsplit(')', 1)[1].split()
    return ((int(f[11]) + int(f[12])) * 10.0, int(a[1].split()[0]) / 1e6)


def crashes():
    log = adb('logcat', '-d', timeout=60)
    bad = [l for l in log.splitlines() if re.search(r'FATAL EXCEPTION|FATAL UNHANDLED|Fatal signal|ANR in com\.zarobitok|MonoDroid.*(Unhandled|UNHANDLED)', l)]
    if bad:
        i = log.splitlines().index(bad[0]); print('\n'.join(log.splitlines()[i:i + 45]))
    return bad
