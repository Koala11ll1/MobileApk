"""Тимчасовий стенд: швидкість. perf.py <мітка>=<apk> …  Кола чергуються, щоб дрейф емулятора не зіпсував порівняння."""
import sys, time, re, json, statistics as st
from lib import *
import uiautomator2 as u2

d = u2.connect(); sh('settings put global hide_error_dialogs 1')
W, H = d.window_size()


def calm():
    """Закрити «… isn't responding» від системи: на слабкому раннері лаунчер емулятора часом не встигає."""
    for _ in range(4):
        if not d(textContains="isn't responding").exists: return
        (d(text='Close app') if d(text='Close app').exists else d(text='Wait')).click_exists(2); time.sleep(2)


def tab(t):
    for _ in range(4):
        calm()
        if d(text=t).wait(timeout=10): d(text=t).click(); return
        print('вкладки не видно, на екрані:', d.app_current(), re.findall(r'text="([^"]+)"', d.dump_hierarchy())[:12], flush=True)
        calm(); sh(f'am start -n {ACT}'); time.sleep(5)
    raise SystemExit('екран недоступний')


def bounds_of(**q):
    e = d(**q); e.wait(timeout=10); b = e.info['bounds']
    return (b['left'] + b['right']) // 2, (b['top'] + b['bottom']) // 2


def delta(f, n=1, settle=1.0):
    a = cpu(); f(); time.sleep(settle); b = cpu()
    return {'cpu': round((b[0] - a[0]) / n, 1), 'main': round((b[1] - a[1]) / n, 1)}


def gfx():
    o = sh(f'dumpsys gfxinfo {PKG}')
    g = lambda p: (re.search(p, o) or [None, '0'])[1]
    return {'frames': int(g(r'Total frames rendered: (\d+)')), 'janky': int(g(r'Janky frames: (\d+)')),
            'p90': int(g(r'90th percentile: (\d+)')), 'p95': int(g(r'95th percentile: (\d+)')), 'p99': int(g(r'99th percentile: (\d+)'))}


def phases():
    """Етапи останнього холодного старту, мс від створення процесу: прив'язка, onCreate, onResume, перший кадр."""
    out, zero = {}, None
    for l in adb('logcat', '-b', 'events', '-b', 'system', '-d', '-v', 'epoch').splitlines():
        if PKG not in l: continue
        m = re.match(r'\s*(\d+\.\d+)', l)
        if not m: continue
        t = float(m[1])
        if 'am_proc_start' in l: zero, out = t, {}
        for k, n in (('am_proc_bound', 'bound'), ('wm_on_create_called', 'create'), ('wm_on_resume_called', 'resume'), ('Displayed ' + PKG, 'shown')):
            if k in l and zero and n not in out: out[n] = round((t - zero) * 1000)
    return out


def start(act):
    """Холодний старт, мс до першого кадру. Інколи емулятор не віддає час — тоді ще раз."""
    for _ in range(5):
        m = re.search(r'TotalTime: (\d+)', sh(f'am start -S -W -n {act}'))
        if m: return int(m[1])
        calm(); time.sleep(3)
    raise SystemExit('no TotalTime')


def floor(new, blank):
    """Де дно: порожній застосунок із шаблону MAUI проти нашого, холодні старти впереміш."""
    install(new); put_store(dataset(20, 3)); adb('install', '-r', '-g', blank, timeout=300)
    b = sh('cmd package resolve-activity --brief com.companyname.blank').splitlines()[-1].strip(); r = {'blank': [], 'new': []}
    for i in range(15):
        for k, a in (('blank', b), ('new', ACT)): r[k].append(start(a)); time.sleep(2.5)
        if i == 1: calm()
    for k, v in r.items(): print('FLOOR', k, 'медіана', st.median(v[3:]), v, flush=True)


def measure(label, ds):
    r = {}
    put_store(dataset(*{'small': (20, 3), 'big': (500, 10)}[ds]))
    calm(); t = []
    for i in range(8):
        t.append(start(ACT)); time.sleep(3)
    r['start_ms'] = round(st.median(t[1:])); r['start_all'] = t; r['phases'] = phases()
    time.sleep(6); a = cpu(); r['start_cpu'], r['start_main'] = round(a[0]), round(a[1])
    r['tick_1s'] = delta(lambda: time.sleep(12), 13)
    r['pss_mb'] = round(int(re.search(r'TOTAL PSS:\s+(\d+)', sh(f'dumpsys meminfo {PKG}'))[1]) / 1024, 1)

    def swipes():
        for a, b in ((0.85, 0.15),) * 4 + ((0.15, 0.85),) * 4:
            sh(f'input swipe {int(W * a)} {int(H * .13)} {int(W * b)} {int(H * .13)} 160'); time.sleep(0.9)
    swipes(); time.sleep(1)                                   # перший прохід — прогрів (створення екранів)
    sh(f'dumpsys gfxinfo {PKG} reset'); r['swipe'] = delta(swipes, 8); r['gfx'] = gfx()

    tab('Додатково'); time.sleep(4)
    x, y = bounds_of(text='+')
    r['plus'] = delta(lambda: [(sh(f'input tap {x} {y}'), time.sleep(.5)) for _ in range(10)], 10)

    tab('Параметри'); time.sleep(3)
    e = [d(className='android.widget.EditText', instance=i).info['bounds'] for i in (0, 1)]
    c = [((b['left'] + b['right']) // 2, (b['top'] + b['bottom']) // 2) for b in e]
    sh(f'input tap {c[0][0]} {c[0][1]}'); time.sleep(2)
    r['blur'] = delta(lambda: [(sh(f'input tap {c[i % 2][0]} {c[i % 2][1]}'), time.sleep(.6)) for i in range(1, 9)], 8)

    sh('input keyevent HOME'); time.sleep(3); calm()
    tick = f'am broadcast -n {PKG}/{PKG}.EarningsWidget -a com.zarobitok.widget.TICK'
    r['widget_hot'] = delta(lambda: [sh(tick) for _ in range(20)], 20)
    cold = []
    for _ in range(3):
        stop(); time.sleep(1); sh(tick + ' -f 32'); time.sleep(3.5); cold.append(cpu()[0])
    r['widget_cold_cpu'] = round(st.median(cold))
    if crashes(): r['CRASH'] = True
    print('RESULT', json.dumps({'label': label, 'ds': ds, **r}), flush=True)
    return r


apks = dict(a.split('=', 1) for a in sys.argv[1:]); allr = {}
if 'blank' in apks: floor(apks['new'], apks['blank']); raise SystemExit
install(list(apks.values())[0]); put_store(dataset(20, 3)); [(sh(f'am start -S -W -n {ACT}'), time.sleep(3)) for _ in range(6)]; sh('input keyevent HOME'); time.sleep(25); calm()   # розігріти емулятор
for rnd in range(2):
    for label, apk in (list(apks.items()) if rnd % 2 == 0 else list(apks.items())[::-1]):
        install(apk); adb('logcat', '-c')
        for ds in ('small', 'big'): allr.setdefault((label, ds), []).append(measure(label, ds))


def pick(r, k):
    for p in k.split('.'): r = r[p]
    return r


print('\n%-22s' % 'median of 2 rounds', *['%14s' % f'{l}/{ds}' for ds in ('small', 'big') for l in apks])
for k in ('start_ms', 'start_cpu', 'start_main', 'tick_1s.cpu', 'tick_1s.main', 'pss_mb', 'swipe.cpu', 'swipe.main', 'gfx.janky', 'gfx.p95', 'gfx.p99',
          'plus.cpu', 'plus.main', 'blur.cpu', 'blur.main', 'widget_hot.cpu', 'widget_hot.main', 'widget_cold_cpu'):
    print('%-22s' % k, *['%14.1f' % st.mean(pick(r, k) for r in allr[(l, ds)]) for ds in ('small', 'big') for l in apks])
