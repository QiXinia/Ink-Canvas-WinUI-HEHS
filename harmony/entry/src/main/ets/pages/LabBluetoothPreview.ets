import { abilityAccessCtrl, common, Permissions } from '@kit.AbilityKit';
import { t } from '@inkcanvas/core';
import { panelBackground, themeTokens } from '@inkcanvas/controls';
import { LAB_BLUETOOTH_PERMISSION, labBluetoothAvailable, labBluetoothGranted, labPairedSensors, LabNativeBluetoothLink }
  from './LabBluetoothNative';
import type { LabPairedSensor } from './LabBluetoothNative';
import { LabBluetoothMetric } from './LabBluetoothSample';
import type { LabBluetoothSession } from './LabBluetoothSession';

const PERMISSIONS: Permissions[] = [LAB_BLUETOOTH_PERMISSION];
const CHOOSE_TIMEOUT_MS = 60000;

@Component
export struct LabBluetoothPreview {
  @Prop dark: boolean = false;
  @Prop viewHeight: number = 640;
  @Prop metric: LabBluetoothMetric = LabBluetoothMetric.Temperature;
  @Prop @Watch('visibilityChanged') inBackground: boolean = false;
  session: LabBluetoothSession | null = null;
  onSample: (seconds: number, value: number) => void = () => {};
  onStop: (message: string) => void = () => {};

  @State private requesting: boolean = false;
  @State private choosing: boolean = false;
  @State private connecting: boolean = false;
  @State private receiving: boolean = false;
  @State private devices: LabPairedSensor[] = [];
  private visible: boolean = false;
  private closed: boolean = false;
  private consentTimeout: number = -1;
  private permissions: abilityAccessCtrl.AtManager | null = null;
  private link: LabNativeBluetoothLink | null = null;
  private readonly permissionChanged = (event: abilityAccessCtrl.PermissionStateChangeInfo): void => {
    if (event.change === abilityAccessCtrl.PermissionStateChangeType.PERMISSION_REVOKED_OPER) {
      this.finish(t('app.presentation.labPermissionDenied'));
    }
  };

  aboutToAppear(): void {
    this.visible = true;
    this.consentTimeout = setTimeout(() => this.finish(''), CHOOSE_TIMEOUT_MS);
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.release();
  }

  private visibilityChanged(): void {
    if (this.inBackground) this.finish('');
  }

  private current(): boolean { return this.visible && !this.closed && !this.inBackground; }

  private metricName(): string {
    switch (this.metric) {
      case LabBluetoothMetric.Humidity: return t('app.presentation.labBluetoothHumidity');
      case LabBluetoothMetric.Pressure: return t('app.presentation.labBluetoothPressure');
      default: return t('app.presentation.labBluetoothTemperature');
    }
  }

  private async chooseDevices(): Promise<void> {
    if (!this.current() || this.requesting || this.choosing || this.connecting) return;
    this.requesting = true;
    try {
      if (!labBluetoothAvailable()) {
        this.finish(t('app.presentation.labSourceUnavailable'));
        return;
      }
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const manager = abilityAccessCtrl.createAtManager();
      if (!labBluetoothGranted(context)) {
        const request = await manager.requestPermissionsFromUser(context, PERMISSIONS);
        if (!this.current()) return;
        if (request.authResults[0] !== abilityAccessCtrl.GrantStatus.PERMISSION_GRANTED) {
          this.finish(t('app.presentation.labPermissionDenied'));
          return;
        }
      }
      if (!this.current() || !labBluetoothGranted(context)) {
        this.finish(t('app.presentation.labPermissionDenied'));
        return;
      }
      try {
        manager.on('selfPermissionStateChange', PERMISSIONS, this.permissionChanged);
        this.permissions = manager;
      } catch { /* The native link also checks permission before and after every operation. */ }
      this.devices = labPairedSensors(context);
      this.choosing = true;
    } catch {
      if (this.current()) this.finish(t('app.presentation.labSourceUnavailable'));
    } finally { this.requesting = false; }
  }

  private select(device: LabPairedSensor): void {
    if (!this.current() || !this.choosing || this.connecting || this.session === null) return;
    const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
    this.connecting = true;
    clearTimeout(this.consentTimeout);
    this.devices = [];
    const link = new LabNativeBluetoothLink(device.address, context);
    this.link = link;
    this.session.start(link, this.metric,
      (seconds: number, value: number): void => {
        if (!this.current()) return;
        this.receiving = true;
        this.onSample(seconds, value);
      }, () => this.finish(t(labBluetoothGranted(context) ? 'app.presentation.labSourceUnavailable' :
        'app.presentation.labPermissionDenied')));
  }

  private finish(message: string): void {
    if (this.closed) return;
    this.release();
    this.onStop(message);
  }

  private release(): void {
    if (this.closed) return;
    this.closed = true;
    clearTimeout(this.consentTimeout);
    this.devices = [];
    if (this.link !== null) this.session?.stopLink(this.link);
    this.link = null;
    if (this.permissions !== null) {
      try { this.permissions.off('selfPermissionStateChange', PERMISSIONS, this.permissionChanged); } catch {}
      this.permissions = null;
    }
  }

  build() {
    if (!this.connecting) {
      Stack({ alignContent: Alignment.Center }) {
        Column({ space: 10 }) {
          Scroll() {
            Column({ space: 10 }) {
              Text(t('app.presentation.labBluetoothTitle')).width('100%').fontSize(18).fontWeight(FontWeight.Medium)
                .fontColor(themeTokens(this.dark).textPrimary)
              Text(t('app.presentation.labBluetoothHint', this.metricName())).width('100%').fontSize(14)
                .fontColor(themeTokens(this.dark).textSecondary)
              if (this.choosing) {
                if (this.devices.length === 0) {
                  Text(t('app.presentation.labBluetoothNoDevices')).width('100%').fontSize(14)
                    .fontColor(themeTokens(this.dark).textPrimary)
                }
                ForEach(this.devices, (device: LabPairedSensor, index: number) => {
                  Button({ type: ButtonType.Normal }) {
                    Text(device.label || t('app.presentation.labBluetoothDevice', String(index + 1)))
                      .width('100%').fontSize(15).fontColor(themeTokens(this.dark).textPrimary)
                  }.width('100%').constraintSize({ minHeight: 44 }).padding(8).borderRadius(8)
                    .backgroundColor(themeTokens(this.dark).surfaceAlt).border({ width: 1, color: themeTokens(this.dark).stroke })
                    .onClick(() => this.select(device))
                }, (device: LabPairedSensor) => device.address)
              }
            }.width('100%')
          }.width('100%').constraintSize({ maxHeight: Math.max(52, Math.min(380, this.viewHeight - 112)) })
            .scrollBar(BarState.Auto)
          Row({ space: 8 }) {
            Button({ type: ButtonType.Normal }) {
              Text(t('dialogs.common.cancel')).fontSize(14).textAlign(TextAlign.Center)
                .fontColor(themeTokens(this.dark).textPrimary)
            }.layoutWeight(1).constraintSize({ minHeight: 44 }).padding(8).borderRadius(8)
              .backgroundColor(themeTokens(this.dark).surfaceAlt).border({ width: 1, color: themeTokens(this.dark).stroke })
              .onClick(() => this.finish(''))
            if (!this.choosing) {
              Button({ type: ButtonType.Normal }) {
                Text(t('app.presentation.labBluetoothChoose')).fontSize(14).fontWeight(FontWeight.Medium)
                  .textAlign(TextAlign.Center).fontColor(this.dark ? Color.Black : Color.White)
              }.layoutWeight(1).constraintSize({ minHeight: 44 }).padding(8).borderRadius(8)
                .backgroundColor(themeTokens(this.dark).accent).enabled(!this.requesting)
                .onClick(() => { void this.chooseDevices(); })
            }
          }.width('100%')
        }.width('90%').constraintSize({ maxWidth: 420 }).padding(14)
          .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
      }.width('100%').height('100%').backgroundColor('#70091420').onClick(() => {})
    } else if (!this.receiving) {
      Stack({ alignContent: Alignment.BottomEnd }) {
        Column({ space: 5 }) {
          Row({ space: 6 }) {
            LoadingProgress().width(20).height(20).color(themeTokens(this.dark).accent)
            Text(this.metricName()).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
          }.justifyContent(FlexAlign.Center).width('100%')
          Button(t('app.presentation.labCameraStop'), { type: ButtonType.Normal }).constraintSize({ minHeight: 44 })
            .width('100%').fontColor(Color.White).backgroundColor('#A62131').borderRadius(8)
            .onClick(() => this.finish(''))
        }.width('46%').constraintSize({ minWidth: 150, maxWidth: 240 }).padding(8).margin({ right: 8, bottom: 8 })
          .borderRadius(12).backgroundColor(panelBackground(this.dark, false))
      }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
    }
  }
}
