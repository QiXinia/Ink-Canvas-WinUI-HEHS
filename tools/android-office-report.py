"""Run only the isolated Office instrumentation, recording metrics without text, screenshots or device IDs."""
import argparse
from base64 import b64decode, b64encode
from hashlib import sha256
import json
import math
from pathlib import Path
import re
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
APKS = ROOT / 'android/app/build/outputs/apk'
TARGET = APKS / 'officeProbe/app-officeProbe.apk'
TEST = APKS / 'androidTest/officeProbe/app-officeProbe-androidTest.apk'
COMPONENT = 'hehs.inkcanvas.qiqi.officeprobe.test/hehs.inkcanvas.qiqi.OfficeDeviceRunner'
SERIAL = re.compile(r'[A-Za-z0-9][A-Za-z0-9_.:-]{0,95}')
SCORES = ('layout', 'colorOverlap', 'textRecall', 'aspectError', 'pdfLayout')
COUNTS = ('width', 'height', 'printed', 'colors', 'referenceColors')


def require(value):
    if not value:
        raise ValueError("Incomplete or invalid Android instrumentation result")


def safe_label(value):
    require(isinstance(value, str) and re.fullmatch(r'[A-Za-z0-9._ $()+-]{1,128}', value))
    return value


def validate_page(page):
    # Recompute acceptance so an accidental change to a device-side pass flag cannot hide a blank page.
    for field in SCORES:
        value = page[field]
        require(type(value) in (int, float) and math.isfinite(value) and value >= 0)
        if field != 'aspectError':
            require(value <= 1.000001)
    for field in COUNTS:
        require(type(page[field]) is int and 0 <= page[field] <= 288 * 288)
    ok = (0 < page['width'] <= 8192 and 0 < page['height'] <= 8192 and page['printed'] > 0
          and page['layout'] >= .65 and page['textRecall'] >= .90 and page['aspectError'] <= .05
          and page['colorOverlap'] >= .20 and page['pdfLayout'] >= .60
          and (page['referenceColors'] < 150 or page['colors'] > 0))
    return ok, {field: page[field] for field in COUNTS + SCORES}


def validate_case(row, expected, index):
    require(row['type'] == 'case' and row['index'] == index and row['name'] == expected['name'])
    count = len(expected['pages'])
    require(row['expected'] == count and type(row['elapsedMs']) is int)
    result = dict(name=expected['name'], index=index, expected=count, elapsedMs=row['elapsedMs'],
                  stage=safe_label(row['stage']), passed=False)
    if 'error' in row:
        result['error'] = safe_label(row['error'])
        return result
    pages = [validate_page(item) for item in row['pages']]
    legacy = expected['name'].endswith(('.doc', '.ppt', '.pps'))
    require(row['legacy'] is legacy)
    for key in ('pdfBytes', 'received', 'pdfPages', 'inkPages'):
        require(type(row[key]) is int)
        result[key] = row[key]
    result['pages'] = [data for _, data in pages]
    result['legacy'] = legacy
    for key in ('token', 'search', 'thumbnail'):
        result[key] = row[key] is True
    result['passed'] = (row['stage'] == 'complete' and row['passed'] is True and row['pdfBytes'] > 0
                        and count == len(pages) == row['received'] == row['pdfPages'] == row['inkPages']
                        and result['token'] and result['search'] and result['thumbnail']
                        and all(ok for ok, _ in pages))
    return result


def parse(output, suite, cases, offset):
    events = []
    for line in output.splitlines():
        if line.startswith(b'INSTRUMENTATION_STATUS: office='):
            record = line.partition(b'=')[2].strip()
            require(0 < len(record) <= 32_768)
            events.append(json.loads(b64decode(record, validate=True)))
    require(len(events) == len(cases) + 2)
    header, *results, end = events
    require(header['type'] == 'start' and header['first'] == offset and header['suite'] == suite)
    require(header['count'] == len(cases) and type(header['sdk']) is int and header['sdk'] >= 26)
    provider = dict(webView=safe_label(header['webView']), version=safe_label(header['version']), sdk=header['sdk'])
    rows = [validate_case(item, expected, i) for i, (item, expected) in enumerate(zip(results, cases), offset)]
    require(end['type'] == 'end' and end['count'] == len(cases))
    success = (end['passed'] == len(cases) and all(row['passed'] for row in rows)
               and b'INSTRUMENTATION_RESULT: officeResult=PASS' in output.splitlines()
               and b'INSTRUMENTATION_CODE: -1' in output.splitlines())
    return provider, rows, success


def run(options):
    require(options.adb and options.adb.is_file() and options.adb.name.lower() == 'adb.exe')
    require(options.serial and SERIAL.fullmatch(options.serial))
    require(1 <= options.batch <= 16 and 60 <= options.timeout <= 3600)
    with zipfile.ZipFile(TEST) as package:
        cases = json.loads(package.read('assets/office-device/manifest.json'))
    start = options.first
    stop = start + options.count if options.count else len(cases)
    require(len(cases) == {'smoke': 8, 'full': 146}[options.suite] and 0 <= start < stop <= len(cases))
    destination = ROOT / 'artifacts/android-office-device' / f'{options.suite}-{start}-{stop - start}.json'
    destination.parent.mkdir(exist_ok=True, parents=True)
    report = dict(suite=options.suite, first=start, count=stop-start, passed=False,
                  apks={p.name: sha256(p.read_bytes()).hexdigest() for p in (TARGET, TEST)}, batches=[])
    destination.write_text(json.dumps(report, indent=2), encoding='utf-8')
    passed = True
    for first in range(start, stop, options.batch):
        batch = cases[first:min(first + options.batch, stop)]
        args = [str(options.adb), '-s', options.serial, 'shell', 'am', 'instrument', '-w', '-r',
                '-e', 'suite', options.suite, '-e', 'first', str(first), '-e', 'count', str(len(batch)), COMPONENT]
        try:
            result = subprocess.run(args, capture_output=True, check=False, timeout=options.timeout,
                                    creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
            require(result.returncode == 0)
            info, rows, ok = parse(result.stdout, options.suite, batch, first)
            report['batches'].append(dict(first=first, provider=info, passed=ok, results=rows))
            print(f"Batch {first}: {sum(row['passed'] for row in rows)}/{len(batch)} passed")
            passed = passed and ok
        except (ValueError, KeyError, TypeError, OSError, subprocess.TimeoutExpired) as error:
            report['batches'].append(dict(first=first, passed=False, error=type(error).__name__))
            passed = False
            break
        finally:
            destination.write_text(json.dumps(report, indent=2), encoding='utf-8')
    report['passed'] = passed
    destination.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(destination)
    if not passed:
        raise SystemExit("Incomplete or failed device checks. See the batch report.")


def self_test():
    # These records exist in memory only. They must never be counted as a device run.
    header = dict(type='start', first=3, suite='smoke', count=1, sdk=35, webView='example.webview', version='1.2')
    page = dict(width=1200, height=900, layout=.90, colorOverlap=.71, textRecall=1.0, aspectError=0.0,
                pdfLayout=.94, printed=305, colors=340, referenceColors=377)
    row = dict(type='case', index=3, name='word-mixed.doc', expected=1, received=1, elapsedMs=130,
               stage='complete', passed=True, pages=[page], pdfBytes=32000, pdfPages=1, inkPages=1, token=True,
               legacy=True, search=True, thumbnail=True)
    end = dict(type='end', passed=1, count=1)
    sample = [dict(name=row['name'], pages=[{}])]

    def packet(*records):
        result = [b'INSTRUMENTATION_STATUS: office=' + b64encode(json.dumps(r).encode()) for r in records]
        return b'\r\n'.join(result + [b'INSTRUMENTATION_RESULT: officeResult=PASS', b'INSTRUMENTATION_CODE: -1'])

    def accepted(output):
        return parse(output, 'smoke', sample, 3)[2]

    require(accepted(packet(header, row, end)))
    for change in (dict(inkPages=0), dict(pdfPages=2), dict(search=False), dict(pages=[dict(page, printed=0)]),
                   dict(pages=[dict(page, textRecall=.8)]), dict(pages=[dict(page, pdfLayout=.3)])):
        require(not accepted(packet(header, {**row, **change}, end)))
    require(not accepted(packet(header, row, end).replace(b'CODE: -1', b'CODE: 0')))
    for records in ((header, end), (header, row, row, end), (header, dict(row, index=4), end)):
        try:
            accepted(packet(*records))
        except ValueError:
            continue
        raise AssertionError('An incomplete, duplicate or reordered result was accepted')
    print('Report parser verified offline without contacting ADB')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    parser.add_argument('--suite', choices=['smoke', 'full'], default='smoke')
    parser.add_argument('--serial')
    parser.add_argument('--adb', type=Path)
    parser.add_argument('--first', type=int, default=0)
    parser.add_argument('--count', type=int, default=0)
    parser.add_argument('--batch', type=int, default=8)
    parser.add_argument('--timeout', type=int, default=900)
    options = parser.parse_args()
    if options.self_test:
        self_test()
    else:
        run(options)
