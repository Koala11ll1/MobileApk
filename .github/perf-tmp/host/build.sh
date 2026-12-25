#!/bin/sh
# Збирає host.apk інструментами SDK з раннера.
set -e
cd "$(dirname "$0")"
BT=$(ls -d "$ANDROID_HOME"/build-tools/3[4-9]* | sort -V | tail -1); AJ=$(ls "$ANDROID_HOME"/platforms/android-3[4-6]/android.jar | sort -V | tail -1)
rm -rf out && mkdir out
javac -nowarn -source 8 -target 8 -bootclasspath "$AJ" -d out HostActivity.java 2>/dev/null || javac -classpath "$AJ" --release 11 -d out HostActivity.java
"$BT/d8" --lib "$AJ" --min-api 24 --output out out/t/host/*.class
"$BT/aapt2" link -I "$AJ" --manifest AndroidManifest.xml --min-sdk-version 24 --target-sdk-version 34 -o out/u.apk
(cd out && zip -q u.apk classes.dex)
"$BT/zipalign" -f 4 out/u.apk out/host.apk
"$BT/apksigner" sign --ks "$KS" --ks-pass pass:android --key-pass pass:android out/host.apk
