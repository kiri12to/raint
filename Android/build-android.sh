#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
: "${RAINT_ANDROID_TOOLS:?Path to Android SDK build tools}"
: "${RAINT_ANDROID_JAR:?Path to SDK android.jar}"
: "${RAINT_ECJ_JAR:?Path to Eclipse Java compiler JAR}"
: "${RAINT_SIGNING_KEY:?Path to signing keystore}"
: "${RAINT_KEY_PASSWORD:?Signing password}"
stage="${RAINT_ANDROID_BUILD:-build}"
mkdir -p "$stage/classes" "$stage/dex"
mapfile -t code < <(find src -type f -name '*.java')
java -jar "$RAINT_ECJ_JAR" -source 1.8 -target 1.8 -bootclasspath "$RAINT_ANDROID_JAR:$RAINT_ANDROID_TOOLS/core-lambda-stubs.jar" -classpath lib/zxing-core-3.5.3.jar -encoding UTF-8 -warn:none -d "$stage/classes" "${code[@]}"
mapfile -t classes < <(find "$stage/classes" -type f -name '*.class')
"$RAINT_ANDROID_TOOLS/d8" --min-api 26 --lib "$RAINT_ANDROID_JAR" --output "$stage/dex" "${classes[@]}" lib/zxing-core-3.5.3.jar
"$RAINT_ANDROID_TOOLS/aapt2" compile --dir res -o "$stage/res.zip"
"$RAINT_ANDROID_TOOLS/aapt2" link -I "$RAINT_ANDROID_JAR" --manifest AndroidManifest.xml -A assets -o "$stage/unsigned.apk" "$stage/res.zip"
python - "$stage" <<'PY'
import pathlib, sys, zipfile
root=pathlib.Path(sys.argv[1])
with zipfile.ZipFile(root/'unsigned.apk','a',zipfile.ZIP_DEFLATED) as apk:
    for asset in (root/'dex').glob('classes*.dex'):
        apk.write(asset, asset.name)
PY
"$RAINT_ANDROID_TOOLS/zipalign" -f 4 "$stage/unsigned.apk" "$stage/aligned.apk"
"$RAINT_ANDROID_TOOLS/apksigner" sign --ks "$RAINT_SIGNING_KEY" --ks-key-alias raint --ks-pass env:RAINT_KEY_PASSWORD --out "$stage/Raint-Android.apk" "$stage/aligned.apk"
"$RAINT_ANDROID_TOOLS/apksigner" verify --verbose "$stage/Raint-Android.apk"
