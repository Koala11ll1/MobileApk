"""Тимчасовий стенд: той самий сценарій користувача на старій і новій збірці, потім порівняння екранів і даних.
e2e.py run <мітка> <apk> [apk, поверх якого оновлюємось]  |  e2e.py diff <a> <b>"""
import sys, os, time, re, json, difflib, hashlib
from lib import *

OUT = '/tmp/e2e'
DAY = '121512002026.00'                     # 15.12.2026 12:00 — фіксована дата, щоб екрани обох збірок збігались


def clock(hhmm, day='1215'): sh(f'date {day}{hhmm.replace(":", "")}2026.00'); sh('am broadcast -a android.intent.action.TIME_SET >/dev/null')


def slide(part, h=2340):
    """Прокрутити на частку висоти повільно, без інерції."""
    a, b = (int(h * .82), int(h * (.82 + part))) if part < 0 else (int(h * .2), int(h * (.2 + part)))
    sh(f'input swipe 30 {a} 30 {b} 1800'); time.sleep(.6)


def seed_fixed():
    r = random.Random(7); K = dt.timezone(dt.timedelta(hours=2))
    t = lambda mo, d, h, m=0: dt.datetime(2026, mo, d, h, m, tzinfo=K)
    a, b, c = guid(r), guid(r), guid(r)
    items = [{'Id': a, 'Label': 'Ред Бул', 'UnitPrice': 25, 'Archived': False}, {'Id': b, 'Label': 'Доставка', 'UnitPrice': 60, 'Archived': False},
             {'Id': c, 'Label': 'Старий тип', 'UnitPrice': 10, 'Archived': True}]
    log, ticks = [], []

    def shift(s, e, rate, brk, rules, ex=()):
        hrs = (e - s).total_seconds() / 3600 - (brk or 0) / 60
        o = {'StartedAtUtc': z(s), 'EndedAtUtc': z(e), 'RatePerHour': rate, 'Earned': round(hrs * rate, 2)}
        if brk is not None: o['BreakMinutes'] = brk
        if rules: o['Rules'] = {'WeekendRate': None, 'NightRate': None, 'NightStartHour': 22, 'NightEndHour': 6}
        log.append(o)
        for i, (it, price) in enumerate(ex): ticks.append({'Id': guid(r), 'ItemId': it, 'AtUtc': z(e - dt.timedelta(minutes=10 + 5 * i)), 'Delta': 1, 'UnitPrice': price})
    shift(t(12, 14, 9), t(12, 14, 17), 120, 30, True, [(a, 25), (a, 25), (b, 60)])
    shift(t(12, 13, 22), t(12, 14, 6), 120, 0, True)                                    # нічна, той самий день завершення
    shift(t(12, 10, 9), t(12, 10, 18), 120, 30, False, [(a, 20), (c, 10)])               # старий формат
    shift(t(12, 5, 10), t(12, 5, 15), 100, None, False, [(b, None)])                     # ще старіший: без перерви й ціни
    for d in (2, 3, 4, 9, 10, 11, 16, 17, 18, 23, 24, 25): shift(t(11, d, 9), t(11, d, 17), 110, 30, False, [(a, 25)] * (d % 4))
    for d in (5, 6, 7): shift(t(10, d, 9), t(10, d, 17), 100, 0, False)
    log.sort(key=lambda e: e['EndedAtUtc'], reverse=True); ticks.sort(key=lambda e: e['AtUtc'], reverse=True)
    st = {'RatePerHour': 120, 'Currency': '₴', 'UnpaidBreakMinutes': 0, 'PlannedHours': 8, 'MonthlyGoal': 5000, 'TaxPercent': 18, 'Theme': 'dark', 'Language': 'uk'}
    side = [{'Id': guid(r), 'Date': '2026-12-12T00:00:00+02:00', 'Title': 'Ремонт', 'Hours': 2.5, 'RatePerHour': 300},
            {'Id': guid(r), 'Date': '2026-12-01', 'Title': 'Доставка', 'Hours': 4, 'RatePerHour': 150}]
    put_store({'shift_state_json': st, 'shift_log_json': log, 'extra_items_json': items, 'extra_ticks_json': ticks, 'side_jobs_json': side})


class Run:
    def __init__(self, label):
        import uiautomator2 as u2
        self.d = u2.connect(); self.d.settings['wait_timeout'] = 12; self.label = label; self.dir = f'{OUT}/{label}'
        os.makedirs(self.dir, exist_ok=True); self.n = 0; self.fail = []; self.lost = 0

    def snap(self, name, shot=True):
        """Дерево екрана: клас, текст, опис, стан, межі. Плюс знімок для попіксельного порівняння."""
        time.sleep(1.2); self.n += 1; import xml.etree.ElementTree as ET
        rows = []
        for n in ET.fromstring(self.d.dump_hierarchy()).iter('node'):
            if n.get('package') not in (PKG, 't.host', 'com.google.android.documentsui', 'com.android.documentsui', 'com.android.permissioncontroller', 'com.google.android.permissioncontroller'): continue
            tx, ds = n.get('text') or '', n.get('content-desc') or ''
            flags = ''.join(f for f, k in (('E', 'enabled'), ('C', 'checked'), ('S', 'selected'), ('K', 'clickable'), ('F', 'focused')) if n.get(k) == 'true')
            if tx or ds or 'K' in flags: rows.append(f"{n.get('class').rsplit('.', 1)[-1]}|{tx}|{ds}|{flags}|{n.get('bounds')}")
        base = f'{self.dir}/{self.n:02d}_{name}'
        rows.sort(key=lambda l: ([int(x) for x in re.findall(r'-?\d+', l.rsplit('|', 1)[1])][1::-1], l))      # вікна в дереві йдуть у довільному порядку
        open(base + '.txt', 'w').write('\n'.join(rows))
        if name.startswith('FAIL'): print('\n'.join('        ' + x[:170] for x in rows[:60]), flush=True)
        if shot:
            try: self.d.screenshot(base + '.png')
            except Exception as e: print('no screenshot', name, e)

    def note(self, name, text): open(f'{self.dir}/{self.n:02d}_{name}.txt', 'w').write(text)

    def tap(self, text, i=0, scroll=False, **q):
        q = q or {'text': text}
        if scroll and not self.d(**q).exists: self.d(scrollable=True).scroll.to(**q)
        e = self.d(**q)
        if not e.wait(timeout=12): raise RuntimeError(f'не знайдено: {q}')
        (e[i] if i else e).click(); time.sleep(1.3)

    def has(self, text, t=8): return self.d(textContains=text).wait(timeout=t)

    def fill(self, now, value):
        """Поле, у якому зараз now (або така підказка), — вписати value."""
        e = self.d(className='android.widget.EditText', text=now, packageName=PKG); e.wait(timeout=8); e.click(); time.sleep(.6)
        self.d(focused=True, className='android.widget.EditText', packageName=PKG).set_text(value); time.sleep(.5)

    def bump(self, sign, row=0, times=1):
        """«+»/«−» у рядку: тиснемо, доки число не зміниться. Загублені дотики рахуємо."""
        for _ in range(times):
            def num():
                ys = self.d(text=sign, packageName=PKG)[row].info['bounds']; y = (ys['top'] + ys['bottom']) / 2
                for e in self.d(className='android.widget.TextView', textMatches=r'\d+', packageName=PKG):
                    b = e.info['bounds']
                    if b['top'] <= y <= b['bottom'] and b['right'] - b['left'] < 120: return int(e.get_text())
            was = num()
            for k in range(4):
                self.d(text=sign, packageName=PKG)[row].click(); time.sleep(1.1)
                if num() != was: break
                self.lost += 1; print('  дотик загубився:', sign, was, flush=True)

    def prompt(self, value, ok):
        """Поле саме в тому вікні, де є кнопка ok: під діалогом видно ще й поля самої сторінки."""
        import xml.etree.ElementTree as ET
        for _ in range(12):
            time.sleep(1)
            for win in ET.fromstring(self.d.dump_hierarchy()):
                nodes = list(win.iter('node')); e = [n for n in nodes if n.get('class') == 'android.widget.EditText']
                if len(e) != 1 or not any(n.get('text') == ok for n in nodes): continue
                b = [int(x) for x in re.findall(r'\d+', e[0].get('bounds'))]; self.d.click((b[0] + b[2]) // 2, (b[1] + b[3]) // 2); time.sleep(1)
                try:                                          # клавіатура, виїжджаючи, інколи зсуває діалог — тоді ще раз
                    self.d(focused=True, className='android.widget.EditText', packageName=PKG).set_text(value, timeout=3); time.sleep(.4)
                    self.tap(ok); return
                except Exception as ex: print('    діалог, ще раз:', type(ex).__name__, flush=True)
        raise RuntimeError('діалог із полем не знайдено: ' + ok)

    def calm(self):
        """Системне «… isn't responding» (лаунчер емулятора на слабкому раннері) — закрити й записати, що було."""
        for _ in range(4):
            t = self.d(textContains="isn't responding")
            if not t.exists: return
            print('    системне вікно:', t.get_text(), flush=True); self.d(text='Close app').click_exists(2) or self.d(text='Wait').click_exists(2); time.sleep(3)

    def step(self, name, f):
        self.calm()
        try: f(); print(f'  ok   {name}', flush=True)
        except Exception as ex:
            self.fail.append(name); print(f'  FAIL {name}: {type(ex).__name__} {str(ex)[:300]}', flush=True); self.snap('FAIL_' + re.sub(r'\W+', '_', name))
            print('        фокус:', sh('dumpsys window | grep mCurrentFocus').strip(), '| процес:', pid(), '| на екрані:', re.findall(r'text="([^"]+)"', self.d.dump_hierarchy())[:14], flush=True)
            print('        ' + sh('logcat -d -t 400 | grep -iE "zarobitok|mono|DOTNET|AndroidRuntime|ANR" | tail -12').replace('\n', '\n        ')[:2500], flush=True); self.calm()
            stop(); sh(f'am start -n {ACT}'); time.sleep(6)      # наступні кроки — з чистого екрана, дані лишаються


def norm_store(s):
    """Дані апки без випадкових Id і секунд — щоб порівнювати дві збірки."""
    def w(o):
        if isinstance(o, dict): return {k: w(v) for k, v in o.items() if k not in ('Id', 'Duration')}
        if isinstance(o, list): return [w(x) for x in o]
        if isinstance(o, str) and re.match(r'\d{4}-\d\d-\d\dT', o): return o[:16]
        if isinstance(o, float): return round(o, 1)
        return o
    out = {}
    for k, v in s.items():
        if k.startswith(('lock_pin_salt', 'lock_pin_hash')): v = '<секрет>'
        out[k] = w(v)
    # виторг поточної зміни залежить від секунд кліків — лишаємо гривні
    return json.dumps(out, ensure_ascii=False, indent=1, sort_keys=True)


def scenario(label, apk, over=None, record=False):
    adb('root'); time.sleep(2); adb('wait-for-device')
    sh('settings put global auto_time 0'); sh('settings put global auto_time_zone 0'); sh('cmd alarm set-timezone Europe/Kyiv'); sh('settings put system screen_off_timeout 1800000')
    sh('rm -f /sdcard/Download/zarobitok*')
    install(over or apk); clock('12:00'); adb('logcat', '-c'); seed_fixed()
    if over: print('  оновлення поверх:', adb('install', '-r', apk, timeout=300).splitlines()[-1])
    R = Run(label); d = R.d
    sh('settings put global hide_error_dialogs 1'); time.sleep(20); R.calm()      # дати емулятору догрузитись після старту системи
    launch = lambda: (sh(f'am start -n {ACT}'), time.sleep(6))

    def tab(t): R.tap(t); time.sleep(1.5)
    def begin(): tab('Додатково'); tab('Зміна'); (slide(.7), slide(.7)); R.tap('Почати зміну')      # стара версія оновлює «початок» лише при появі вкладки

    def tabs():
        launch(); R.has('Зміна не активна', 20); R.snap('shift_idle'); tab('Додатково'); R.snap('extras_idle'); tab('Журнал'); time.sleep(2); R.snap('history')
        tab('Статистика'); time.sleep(2); R.snap('stats'); slide(-.6); R.snap('stats2'); tab('Параметри'); R.snap('set1')
        for i in range(2, 6): slide(-.55); R.snap(f'set{i}')
    R.step('усі вкладки', tabs)

    def day():
        tab('Журнал'); R.tap('', textContains='09:00 — 18:00'); R.has('Закрити'); R.snap('day_single')
        slide(-.4); time.sleep(1); R.bump('+', times=2); R.snap('day_plus'); R.bump('−'); R.snap('day_minus')
        R.tap('Закрити', scroll=True); R.snap('history_after_day')
        R.tap('', textContains='09:00 — 17:00'); R.has('Закрити'); R.snap('day_two_shifts'); d.press('back'); time.sleep(1.5)
    R.step('деталі дня, +/−', day)

    def edit():
        R.tap('', textContains='09:00 — 18:00'); R.tap('✎'); R.prompt('08:30', 'Далі'); R.prompt('17:15', 'Зберегти'); time.sleep(1); R.snap('day_edited'); d.press('back'); time.sleep(1.5); R.snap('history_edited')
    R.step('правка часу зміни', edit)

    def cal():
        R.tap('Календар'); R.snap('cal_dec'); R.tap('‹'); R.snap('cal_nov'); R.tap('›'); R.tap('14'); R.has('Закрити'); R.snap('cal_day'); d.press('back'); time.sleep(1.2); R.tap('Список'); R.snap('history_back')
    R.step('календар', cal)

    def add():
        R.tap('＋ Зміна'); R.prompt('15.12.2026', 'Далі'); R.prompt('07:00', 'Далі'); R.prompt('09:00', 'Додати'); time.sleep(1.5); R.snap('history_added')
        R.tap('＋ Зміна'); R.prompt('15.12.2026', 'Далі'); R.prompt('08:00', 'Далі'); R.prompt('10:00', 'Додати'); R.snap('overlap_refused'); R.tap('OK')
        R.tap('✕'); R.snap('delete_ask'); R.tap('Видалити'); time.sleep(1.5); R.snap('history_deleted')
    R.step('додати / відмова / видалити', add)

    def stats():
        tab('Статистика'); (slide(.7), slide(.7)); R.tap('‹'); R.snap('stats_nov'); R.tap('', textContains='▾'); R.snap('stats_pick'); R.tap('', textContains='Жовтень'); R.snap('stats_oct')
        R.tap('Звіт за період (PDF)', scroll=True); R.tap('Минулий місяць'); time.sleep(5); d.press('back'); time.sleep(1.5)
        if d.app_current()['package'] != PKG: d.press('back'); time.sleep(1)
        for p in sh(f'ls /data/data/{PKG}/cache/*.pdf').split(): adb('pull', p, f'{R.dir}/')
    R.step('статистика, PDF', stats)

    def shift():
        clock('13:00'); tab('Зміна'); (slide(.7), slide(.7)); R.tap('Почати зміну'); R.has('Завершити зміну'); time.sleep(1); clock('14:00'); time.sleep(2); R.note('alarms_running', alarms()); R.snap('shift_running', False)
        R.note('store_running', norm_store(get_store())); tab('Додатково'); R.snap('extras_running'); R.bump('+', times=2); R.bump('+', row=1); R.snap('extras_plus'); R.bump('−'); R.snap('extras_minus')
        R.tap('⋯'); R.snap('extras_menu'); R.tap('Змінити ціну'); R.prompt('35', 'Зберегти'); R.snap('extras_price'); R.bump('+'); R.bump('−', times=2); R.snap('extras_price_minus')
        R.fill('Наприклад: продав ред бул', 'Кава'); R.fill('Ціна за одиницю', '40,5'); d.press('back'); time.sleep(1); R.tap('Додати тип'); time.sleep(1); R.snap('extras_new')
        R.tap('⋯', i=0); R.tap('Перейменувати'); R.prompt('Кава велика', 'Зберегти'); R.snap('extras_renamed'); R.tap('⋯'); R.tap('Прибрати зі списку'); R.tap('Прибрати'); R.snap('extras_removed')
        tab('Зміна'); clock('14:30'); time.sleep(1.5); R.tap('Завершити зміну'); time.sleep(1); R.snap('shift_stopped'); tab('Журнал'); time.sleep(2); R.snap('history_after_shift')
    R.step('жива зміна й допзаробіток', shift)

    def side():
        tab('Додатково'); R.tap('', textStartsWith='＋ Підробіток'); R.snap('side'); R.fill('4 або 2:30', '2:30'); R.fill('300', '200'); d.press('back'); time.sleep(1); R.snap('side_preview'); R.tap('Додати підробіток', scroll=True); time.sleep(1)
        slide(-.4); R.snap('side_added'); R.tap('', description='Видалити'); R.tap('Видалити'); R.snap('side_deleted'); R.tap('Закрити'); R.snap('extras_side')
    R.step('підробіток', side)

    def setts():
        tab('Параметри'); d(scrollable=True).scroll.toBeginning(); time.sleep(1); R.fill('120', '130.5'); R.fill('₴', 'грн'); R.fill('130.5', '130.5'); d.press('back'); time.sleep(1); R.note('state1', norm_store(get_store())); R.snap('set_rate', False)
        d(scrollable=True).scroll.to(text='Щоденне нагадування почати зміну'); time.sleep(1); R.snap('set_mid'); sw = d(className='android.widget.Switch'); sw[0].click(); time.sleep(1.5)
        if d.app_current()['package'] != PKG or d(textContains='Allow').exists: d(textMatches='(?i)allow').click(); time.sleep(1)
        R.note('state2', norm_store(get_store())); tab('Зміна'); R.snap('shift_new_currency')
    R.step('налаштування', setts)

    def pickers():
        """Системні вікна часу й дати: пересунути початок зміни, отримати відмову за накладку, вибрати день підробітку."""
        clock('14:40'); begin(); R.has('Завершити зміну'); time.sleep(1); pick_time(d, '14', '35', lambda: R.snap('time_dialog', False)); R.snap('moved_shift', False); R.note('moved_start', norm_store(get_store()))
        pick_time(d, '13', '45'); R.snap('start_refused', False); R.tap('OK'); R.note('refused_start', norm_store(get_store())); R.tap('Завершити зміну'); time.sleep(1)
        tab('Додатково'); R.tap('', textStartsWith='＋ Підробіток'); d(className='android.widget.EditText', text='15.12.2026').click(); time.sleep(2); R.snap('date_dialog', False)
        d(text='3').click(timeout=8); time.sleep(.6); d(resourceId='android:id/button1').click(); time.sleep(1.5); R.snap('date_chosen'); R.tap('Закрити')
    R.step('вибір часу й дати', pickers)

    def autostop():
        clock('15:00'); begin(); R.has('Завершити зміну'); d.press('home'); time.sleep(1.5); clock('23:01'); time.sleep(75)
        R.note('autostop_store', norm_store(get_store())); R.note('autostop_notification', notifications()); launch(); R.snap('after_autostop'); R.note('alarms_idle', alarms())
    R.step('автозавершення у фоні + сповіщення', autostop)

    def look():
        tab('Параметри'); d(scrollable=True).scroll.to(text='Мова'); R.tap('Темна'); R.snap('theme_menu'); R.tap('Світла'); time.sleep(1.5); R.snap('light_set'); tab('Журнал'); time.sleep(2); R.snap('light_history'); R.tap('Календар'); R.snap('light_cal'); R.tap('Список')
        tab('Статистика'); time.sleep(1.5); R.snap('light_stats'); tab('Зміна'); R.snap('light_shift')
        tab('Параметри'); d(scrollable=True).scroll.to(text='Українська'); R.tap('Українська'); R.tap('English'); time.sleep(6); R.snap('en_set'); R.tap('Shift'); R.snap('en_shift'); R.tap('Journal'); time.sleep(2); R.snap('en_log'); R.tap('Statistics'); time.sleep(2); R.snap('en_stats')
        R.tap('Settings'); d(scrollable=True).scroll.to(text='English'); R.tap('English'); R.tap('Українська'); time.sleep(6)
        d(scrollable=True).scroll.to(text='Світла'); R.tap('Світла'); R.tap('Темна'); time.sleep(1.5); R.snap('dark_again')
    R.step('тема й мова', look)

    def pin():
        k = lambda s: [d(text=c).click() or time.sleep(.35) for c in s]
        clock('23:20'); tab('Параметри'); d(scrollable=True).scroll.to(text='PIN-код при вході'); time.sleep(1)
        b = d(text='PIN-код при вході').info['bounds']
        sw = min((s for s in d(className='android.widget.Switch')), key=lambda s: abs((s.info['bounds']['top'] + s.info['bounds']['bottom']) / 2 - (b['top'] + b['bottom']) / 2)); sw.click(); time.sleep(2)
        R.snap('pin_create', False); k('1234'); R.tap('Далі'); k('1234'); R.tap('Далі'); time.sleep(2); R.snap('pin_on', False)
        d.press('home'); time.sleep(2); clock('23:30'); launch(); R.snap('pin_lock', False); k('9999'); time.sleep(1); R.snap('pin_wrong', False); k('1234'); time.sleep(2); R.snap('pin_ok', False)
        d(scrollable=True).scroll.to(text='Змінити PIN'); R.tap('Змінити PIN'); d.press('home'); time.sleep(2); clock('23:40'); launch(); R.snap('pin_over_change', False); k('1234'); time.sleep(2); R.snap('pin_verify_below', False); R.tap('Скасувати')
        if not record: stop(); launch(); R.snap('pin_cold', False); k('1234'); time.sleep(3); R.snap('pin_cold_ok', False)
        tab('Параметри'); d(scrollable=True).scroll.to(text='PIN-код при вході'); time.sleep(1); b = d(text='PIN-код при вході').info['bounds']
        sw = min((s for s in d(className='android.widget.Switch')), key=lambda s: abs((s.info['bounds']['top'] + s.info['bounds']['bottom']) / 2 - (b['top'] + b['bottom']) / 2)); sw.click(); time.sleep(2); k('1234'); time.sleep(2); R.snap('pin_off')
    R.step('PIN', pin)

    def files():
        tab('Параметри'); R.tap('Зберегти копію на телефон', scroll=True); time.sleep(2); R.snap('backup_saved', False); R.tap('OK')
        f = sh('ls -t /sdcard/Download/ | grep zarobitok-backup | head -1'); b = json.loads(sh(f'cat /sdcard/Download/{f}')); R.note('backup', norm_store(b))
        R.tap('Експорт у CSV (Excel)', scroll=True); time.sleep(4); R.note('csv', sh(f'cat /data/data/{PKG}/cache/*.csv')); d.press('back'); time.sleep(1.5)
        if d.app_current()['package'] != PKG: d.press('back'); time.sleep(1)
        tab('Журнал'); R.tap('✕'); R.tap('Видалити'); time.sleep(1); R.note('before_restore', norm_store(get_store()))
        tab('Параметри'); R.tap('Відновити з копії', scroll=True); time.sleep(4); R.d(textContains='zarobitok-backup').click(timeout=15); time.sleep(3); R.snap('restore_ask', False); R.tap('Замінити'); time.sleep(2); R.snap('restored', False); R.tap('OK')
        R.note('after_restore', norm_store(get_store())); tab('Журнал'); time.sleep(1.5); R.snap('history_restored')
    R.step('копія, CSV, відновлення', files)

    def shortcuts():
        clock('23:50'); d.press('home'); sh(f'am start -a com.zarobitok.action.START_SHIFT -n {ACT}'); time.sleep(5); tab('Зміна'); R.snap('shortcut_start', False)
        d.press('home'); sh(f'am start -a com.zarobitok.action.STOP_SHIFT -n {ACT}'); time.sleep(4); R.snap('shortcut_stop', False)
    R.step('ярлики', shortcuts)

    def widget():
        adb('install', '-r', os.path.dirname(os.path.abspath(__file__)) + '/host/out/host.apk'); sh('appwidget grantbind --package t.host --user 0')
        sh('am start -n t.host/.HostActivity'); time.sleep(4); R.snap('widget_idle'); launch(); begin(); time.sleep(1)
        sh('am start -n t.host/.HostActivity'); time.sleep(3); R.snap('widget_running', False); R.note('alarms_widget', alarms()); d(textStartsWith='+1').click(timeout=8); time.sleep(2); R.snap('widget_plus', False)
        if not record: stop(); time.sleep(1); d(textStartsWith='+1').click(timeout=8); time.sleep(6); R.snap('widget_plus_cold', False); R.note('widget_store', norm_store(get_store()))
        launch(); tab('Додатково'); R.snap('extras_after_widget', False); tab('Зміна'); R.tap('Завершити зміну'); sh('am start -n t.host/.HostActivity'); time.sleep(3); R.snap('widget_stopped')
    R.step('віджет', widget)

    def midnight():
        """Зміна не йде, віджет на екрані, настала нова доба: «сьогодні» має початись із нуля."""
        sh('am start -n t.host/.HostActivity'); time.sleep(3); R.note('alarms_idle_widget', alarms()); R.snap('widget_before_midnight', False)
        sh('date 121600152026.00'); time.sleep(8); R.snap('widget_after_midnight', False); R.note('alarms_after_midnight', alarms())
    if not record: R.step('північ', midnight)

    def reboot():
        clock('00:30', '1216'); launch(); begin(); time.sleep(1); sh(f'am broadcast -a android.intent.action.MY_PACKAGE_REPLACED -n {PKG}/{PKG}.BootReceiver'); time.sleep(2); R.note('alarms_boot', alarms())
        stop(); launch(); tab('Зміна'); R.snap('relaunch', False); R.tap('Завершити зміну'); R.note('final_store', norm_store(get_store()))
    if not record: R.step('перезапуск', reboot)

    bad = crashes(); print('  збоїв у logcat:', len(bad)); R.note('crash_log', sh(f'cat {STORE} | grep crash_log_json || true'))
    print(f'E2E {label}: кроків із помилкою {len(R.fail)}: {R.fail}; загублених дотиків: {R.lost}', flush=True)


def save_profile(path, port=9999):
    """Забрати профіль у профайлера Mono всередині апки (протокол aprofutil: рядок «save» у відповідь на порт)."""
    import socket
    adb('forward', f'tcp:{port}', f'tcp:{port}'); c = socket.create_connection(('127.0.0.1', port), 20); c.sendall(b'save\n'); c.settimeout(60); buf = b''
    while True:
        b = c.recv(65536)
        if not b: break
        buf += b
    open(path, 'wb').write(buf); print('профіль:', len(buf), 'байтів', buf[:12])


def pick_time(d, h, m, seen=lambda: None):
    """Вибрати час у системному вікні, вписавши цифри."""
    d(className='android.widget.EditText', packageName=PKG).click(); time.sleep(2.5); seen()
    d(resourceId='android:id/toggle_mode').click(timeout=8); time.sleep(1.5)
    d(resourceId='android:id/input_hour').set_text(h); d(resourceId='android:id/input_minute').set_text(m); time.sleep(.8)
    d(resourceId='android:id/button1').click(); time.sleep(2.5)


def start_probe(*pairs):
    """З якого часу починається зміна: екран простояв відкритим, апку лишили на ніч, час вибрала людина. Плюс робота згорнутої апки."""
    K = dt.timezone(dt.timedelta(hours=2)); loc = lambda x: dt.datetime.fromisoformat(x[:19].rstrip('Z') + '+00:00').astimezone(K).strftime('%d.%m %H:%M')
    adb('root'); time.sleep(2); sh('settings put global auto_time 0'); sh('settings put global auto_time_zone 0'); sh('cmd alarm set-timezone Europe/Kyiv'); sh('settings put system screen_off_timeout 1800000')
    for pair in pairs:
        label, apk = pair.split('=', 1); install(apk); clock('14:00'); adb('logcat', '-c'); seed_fixed(); R = Run(f'start_{label}'); d = R.d; R.calm()
        def say(what):
            s = get_store(); st = s['shift_state_json'].get('StartedAtUtc'); f = d(className='android.widget.EditText', packageName=PKG)
            new = [f"{loc(e['StartedAtUtc'])}–{loc(e['EndedAtUtc'])} {e['Earned']:.0f}₴" for e in s['shift_log_json'] if e['EndedAtUtc'] > '2026-12-15T11']
            print(f"  [{label}] {what:<44} поле: {f.get_text() if f.exists else '—':<6} зміна: {'з ' + loc(st) if st else 'не йде':<14} нове в журналі: {new}", flush=True)
        def icon(): sh(f'am start -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -f 0x10200000 -n {ACT}'); time.sleep(4)
        icon(); time.sleep(4); R.calm(); say('14:00 відкрили апку')
        clock('14:20'); time.sleep(62); say('екран стоїть відкритим, уже 14:21')
        R.tap('Почати зміну'); say('«Почати» о 14:21')
        clock('18:00'); time.sleep(2); R.tap('Завершити зміну'); say('«Завершити» о 18:00')
        d.press('home'); time.sleep(3); clock('09:00', '1216'); time.sleep(2); p = pid(); icon(); say(f'ранок, 09:00, відкрили (той самий процес: {p == pid()})')
        R.tap('Почати зміну'); time.sleep(1.5); say('«Почати» о 09:00')
        stop(); clock('10:00', '1217'); seed_fixed(); icon(); time.sleep(3); pick_time(d, '08', '30'); say('10:00, вибрали 08:30')
        d.press('home'); time.sleep(3); icon(); say('згорнули й повернулись'); time.sleep(62); say('минула хвилина')
        R.tap('Почати зміну'); say('«Почати»')
        t = pid(); a = cpu(); time.sleep(10); b = cpu(); d.press('home'); time.sleep(2.5); c = cpu(); time.sleep(6); e = cpu()
        print(f"  [{label}] головний потік: на екрані {(b[1] - a[1]) / 10:.1f} мс/с, згорнута {(e[1] - c[1]) / 6:.1f} мс/с", flush=True)
        icon(); d(text='Додатково').click(); time.sleep(3); d.press('home'); time.sleep(2.5); c = cpu(); time.sleep(6); e = cpu(); print(f"  [{label}] згорнута на вкладці «Додатково»: {(e[1] - c[1]) / 6:.2f} мс/с", flush=True)
        icon(); d(text='Зміна').click(); time.sleep(2); R.tap('Завершити зміну'); d(text='Журнал').click(); time.sleep(3); days = lambda: [x for x in re.findall(r'text="([^"]+)"', d.dump_hierarchy()) if x in ('Сьогодні', 'Вчора') or re.fullmatch(r'\d\d\.\d\d\.2026', x)][:3]
        was = days(); d.press('home'); time.sleep(3); clock('07:00', '1218'); time.sleep(2); icon(); print(f"  [{label}] журнал, дні: {was} → наступного ранку {days()}", flush=True); d(text='Зміна').click(); time.sleep(2); R.tap('Почати зміну'); d.press('home'); time.sleep(3)
        icon(); say('повернулись до зміни'); x = d(textStartsWith='Зміна триває').get_text(); time.sleep(3); print(f"  [{label}] лічильник іде далі: {x} → {d(textStartsWith='Зміна триває').get_text()}; збоїв: {len(crashes())}", flush=True)


def alarms():
    """Будильники апки: тип, повтор, дія — без моментів часу."""
    o = sh('dumpsys alarm'); rows = set()
    for m in re.finditer(r'(RTC_WAKEUP|RTC|ELAPSED_WAKEUP|ELAPSED) #\d+: Alarm\{[^}]*com\.zarobitok\.app\}(.*?)(?=(?:RTC|ELAPSED)(?:_WAKEUP)? #\d+: Alarm|\n\S)', o, re.S):
        tag = re.search(r'tag=(\S+)', m[2]); rep = re.search(r'repeatInterval=(\d+)', m[2]); rows.add(f'{m[1]} {tag and tag[1]} repeat={rep and rep[1]}')
    return '\n'.join(sorted(rows))


def notifications():
    o = sh('dumpsys notification --noredact'); i = o.find('pkg=' + PKG)
    return '\n'.join(re.findall(r'android\.(?:title|text)=.*', o[i:i + 4000])[:4]) if i >= 0 else '(немає)'


def diff(a, b):
    """Різниця двох прогонів: тексти екранів, межі (±2 px), дані, пікселі, PDF."""
    from PIL import Image, ImageChops
    fa, fb = (sorted(os.listdir(f'{OUT}/{x}')) for x in (a, b)); same = bad = 0
    print('лише в одному:', sorted(set(fa) ^ set(fb)))
    bnd = lambda l: [int(x) for x in re.findall(r'-?\d+', l.rsplit('|', 1)[1])] if l.count('|') >= 4 else None

    def eq(x, y):
        if x == y: return True
        bx, by = bnd(x), bnd(y)
        return bool(bx and by and x.rsplit('|', 1)[0] == y.rsplit('|', 1)[0] and max(abs(p - q) for p, q in zip(bx, by)) <= 2)
    for f in [f for f in fa if f in fb and f.endswith('.txt')]:
        x, y = (open(f'{OUT}/{q}/{f}').read().splitlines() for q in (a, b))
        if len(x) == len(y) and all(eq(p, q) for p, q in zip(x, y)): same += 1; continue
        bad += 1; print(f'--- {f}')
        for l in [l for l in difflib.unified_diff(x, y, lineterm='', n=0) if not l.startswith(('---', '+++', '@@'))][:30]: print('   ', l[:200])
    print(f'екранів і даних однакових: {same}, з різницею: {bad}')
    px = []
    for f in [f for f in fa if f in fb and f.endswith('.png')]:
        x, y = (Image.open(f'{OUT}/{q}/{f}').convert('RGB') for q in (a, b))
        if x.size != y.size: px.append((100.0, f)); continue
        h = int(x.size[1] * .04); box = (0, h, *x.size)              # без статус-бару
        dif = ImageChops.difference(x.crop(box), y.crop(box)).convert('L').point(lambda v: 255 if v > 24 else 0)
        p = 100.0 * (1 - dif.histogram()[0] / (dif.size[0] * dif.size[1])); px.append((p, f))
        if .1 < p < 3: print(f'   {f}: {p:.2f}% у межах {dif.getbbox()}')
    for key in ('pin_over_change', 'pin_verify_below', 'widget_running', 'widget_plus_cold', 'widget_before_midnight', 'widget_after_midnight', 'autostop_notification', 'time_dialog', 'date_dialog', 'restored',
                'alarms_running', 'alarms_widget', 'alarms_idle_widget', 'alarms_after_midnight', 'alarms_boot', 'moved_start'):
        for q in (a, b):
            for f in [f for f in (fa if q == a else fb) if f.endswith(key + '.txt')]:
                t = [l.split('|')[1] or l.split('|')[2] if l.count('|') >= 4 else l for l in open(f'{OUT}/{q}/{f}').read().splitlines()]
                print(f'[{q}] {key}:', ' ¦ '.join(x for x in t if x.strip())[:420])
    px.sort(reverse=True); print('пікселі, найбільші різниці, %:', [(f'{p:.2f}', f) for p, f in px[:14]], 'усього знімків', len(px))
    for q in (a, b):
        for f in sorted(x for x in os.listdir(f'{OUT}/{q}') if x.endswith('.pdf')):
            print(q, f, os.path.getsize(f'{OUT}/{q}/{f}'), hashlib.md5(run('pdftotext', '-layout', f'{OUT}/{q}/{f}', '-').encode()).hexdigest())


if __name__ == '__main__':
    if sys.argv[1] == 'run': scenario(*sys.argv[2:])
    elif sys.argv[1] == 'pick': start_probe(*sys.argv[2:])
    elif sys.argv[1] == 'record':
        adb('root'); time.sleep(2); sh('setprop debug.mono.profile aot:port=9999'); scenario('record', sys.argv[2], None, True); save_profile(sys.argv[3])
    else: diff(*sys.argv[2:4])
