import { common } from '@kit.AbilityKit';
import { deviceInfo } from '@kit.BasicServicesKit';
import { util } from '@kit.ArkTS';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { OfficePageSource, OFFICE_RENDERER_URL, officeRendererResource } from './OfficePageSource';
import { ProbeInput, runCase } from './ProbeCase';
import { NAMES, SUITE_ID, EMPTY_CLOUD } from './ProbeIdentity';

interface ProbeStart {
  type: string;
  suite: string;
  first: number;
  count: number;
  sdk: number;
  webView: string;
  version: string;
  bundleMode: string;
  suiteId: string;
}

interface ProbeEnd {
  type: string;
  count: number;
  passed: number;
  elapsedMs: number;
}

@Entry
@Component
struct OfficeProbe {
  private source: OfficePageSource = new OfficePageSource();
  private run: string = Date.now().toString();
  private events: string[] = [];
  private started: boolean = false;
  private stopped: boolean = false;
  private timer: number = -1;
  @State private status: string = '正在加载本地 ArkWeb 资源';
  @State private rows: string[] = [];
  @State private finished: boolean = false;
  @State private success: boolean = false;

  private log(record: Object, index: number): void {
    const bytes = util.TextEncoder.create('utf-8').encodeInto(JSON.stringify(record));
    const encoded = new util.Base64Helper().encodeToStringSync(bytes);
    const chunks = Math.ceil(encoded.length / 640);
    for (let i = 0; i < chunks; i++) {
      const line = 'ICQ1:' + this.run + ':' + index + ':' + i + ':' + chunks + ':' +
        encoded.slice(i * 640, (i + 1) * 640);
      this.events.push(line);
      hilog.info(0, 'OfficeProbe', '%{public}s', line);
    }
  }

  private async start(): Promise<void> {
    if (this.started || this.stopped) return;
    this.started = true;
    clearTimeout(this.timer);
    const begin = Date.now();
    try {
      const ctx = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const ctrl = this.source.controller;
      if (await ctrl.runJavaScript('!!window.courseware') !== 'true') throw new Error('renderer');
      const version = JSON.parse(await ctrl.runJavaScript(
        "(() => {const m=navigator.userAgent.match(/(?:ArkWeb|Chrome)\\/([0-9.]+)/);return m?m[1]:'unknown'})()")) as string;
      const start: ProbeStart = { type: 'start', suite: 'smoke', first: 0, count: NAMES.length,
        sdk: deviceInfo.sdkApiVersion, webView: 'ArkWeb', version: version, suiteId: SUITE_ID,
        bundleMode: EMPTY_CLOUD ? 'empty-cloud' : 'isolated' };
      this.log(start, 0);
      const manifest = await ctx.resourceManager.getRawFileContent('office-device/manifest.json');
      const items = JSON.parse(util.TextDecoder.create('utf-8').decodeToString(manifest)) as ProbeInput[];
      if (items.length !== NAMES.length) throw new Error('input');
      let total = 0;
      for (let i = 0; i < items.length; i++) {
        if (this.stopped) return;
        this.status = '正在验证 ' + (i + 1) + ' / ' + items.length + '   ' + NAMES[i];
        const row = await runCase(ctx, this.source, items[i], i, this.run);
        if (this.stopped) return;
        this.log(row, i + 1);
        if (row.passed) total++;
        const detail = row.passed ? row.inkPages + ' 页笔迹已回读' : '失败阶段 ' + row.stage;
        this.rows = this.rows.concat([(row.passed ? '✓  ' : '×  ') + row.name + '    ' + detail]);
      }
      const end: ProbeEnd = { type: 'end', count: items.length, passed: total, elapsedMs: Date.now() - begin };
      this.log(end, items.length + 1);
      this.success = total === items.length;
      this.status = '已通过 ' + total + ' / ' + items.length + '   用时 ' + Math.ceil(end.elapsedMs / 1000) + ' 秒';
    } catch {
      this.status = '测试未完成，请检查 ArkWeb 和本地资源';
      hilog.error(0, 'OfficeProbe', 'Test run incomplete');
    } finally {
      this.finished = true;
    }
  }

  aboutToAppear(): void {
    this.timer = setTimeout(() => { this.start(); }, 12000);
  }

  aboutToDisappear(): void {
    this.stopped = true;
    clearTimeout(this.timer);
    this.source.close();
  }

  build() {
    Stack() {
      Web({ src: OFFICE_RENDERER_URL, controller: this.source.controller })
        .width('100%').height('100%').opacity(0)
        .javaScriptAccess(true)
        .fileAccess(false)
        .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== OFFICE_RENDERER_URL)
        .onInterceptRequest(event => officeRendererResource(event.request.getRequestUrl()))
        .onPageEnd(event => { if (event.url === OFFICE_RENDERER_URL) this.start(); })
        .hitTestBehavior(HitTestMode.None)
      Scroll() {
        Column({ space: 12 }) {
          Text(EMPTY_CLOUD ? '仅限空白云设备 · 同包名测试' : '独立测试包 · 请勿发布')
            .fontSize(15).fontWeight(FontWeight.Bold).fontColor('#FACA69')
          Text('Office 离线验收').fontSize(27).fontWeight(FontWeight.Bold).fontColor('#FFFFFF')
          Text(this.status).fontSize(17).fontColor(this.success ? '#79E1BE' : '#E7EDFF')
          ForEach(this.rows, (line: string) => {
            Text(line).fontSize(14).fontColor(line.startsWith('✓') ? '#94EACB' : '#FFAE9B')
              .padding(10).width('100%').backgroundColor('#213046').borderRadius(10)
          }, (line: string) => line)
          if (this.finished && this.events.length > 0) {
            Button('重新输出本次验收日志').fontSize(15)
              .onClick(() => {
                for (const line of this.events) hilog.info(0, 'OfficeProbe', '%{public}s', line);
              })
          }
          Text('批次 ' + this.run + '   构建 ' + SUITE_ID.slice(0, 12)).fontSize(12).fontColor('#ACB9CD')
        }.alignItems(HorizontalAlign.Start).width('100%').padding(20)
      }.width('100%').height('100%')
    }.width('100%').height('100%').backgroundColor('#101E33')
  }
}
