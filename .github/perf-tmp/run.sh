#!/usr/bin/env bash
# Тимчасовий стенд: запускається всередині емулятора в CI. run.sh perf | e2e
set -u
cd "$(dirname "$0")"
export KS=/tmp/k.jks PYTHONUNBUFFERED=1
BT=$(ls -d "$ANDROID_HOME"/build-tools/3[4-9]* | sort -V | tail -1)
[ -f $KS ] || keytool -genkeypair -keystore $KS -storepass android -keypass android -alias a -keyalg RSA -dname CN=t -validity 1000 >/dev/null 2>&1
for l in base new prof; do [ -f /tmp/apk/$l/app.apk ] || continue; "$BT/apksigner" sign --ks $KS --ks-pass pass:android --key-pass pass:android /tmp/apk/$l/app.apk; ls -la /tmp/apk/$l/app.apk; done
adb root; sleep 3; adb wait-for-device
adb shell wm size 1080x2340; adb shell wm density 450
adb shell settings put global window_animation_scale 1; adb shell settings put secure show_ime_with_hard_keyboard 1
sleep 3
if [ "$1" = perf ]; then python3 perf.py base=/tmp/apk/base/app.apk new=/tmp/apk/new/app.apk; exit 0; fi
bash host/build.sh || echo "HOST BUILD FAILED"
if [ "$1" = record ]; then
  python3 e2e.py record /tmp/apk/prof/app.apk /tmp/custom.aotprofile
  echo "=====PROFILE"; gzip -9c /tmp/custom.aotprofile | base64 -w 180; echo "=====END"; exit 0
fi
python3 e2e.py run base /tmp/apk/base/app.apk
python3 e2e.py run new /tmp/apk/new/app.apk /tmp/apk/base/app.apk
echo "===== DIFF"; python3 e2e.py diff base new
exit 0
