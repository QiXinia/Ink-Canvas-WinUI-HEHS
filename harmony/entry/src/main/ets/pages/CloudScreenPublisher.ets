import { t } from '@inkcanvas/core';
import { panelBackground } from '@inkcanvas/controls';
import { CloudPresentationLogin } from './CloudPresentationLogin';
import { PresentationBackButton } from './PresentationBackButton';
import { cloudScreenConnection } from './CloudScreenConnection';
import { CloudScreenEnd, CloudScreenPhase, CloudScreenPublish } from './CloudScreenPublish';
import type { CloudScreenCapture } from './CloudScreenPublish';
import { PresentationScreen } from './PresentationScreen';

export class CloudScreenNavigation {
  private close: (() => void) | null = null;

  bind(close: (() => void) | null): void { this.close = close; }

  suspend(): void { this.close?.(); }
}

@Component
export struct CloudScreenPublisher {
  @Prop dark: boolean = false;
  @Prop viewWidth: number = 0;
  @Prop @Watch('availabilityChanged') allowed: boolean = true;
  @Prop @Watch('availabilityChanged') inBackground: boolean = false;
  navigation: CloudScreenNavigation = new CloudScreenNavigation();
  onModal: (modal: boolean) => void = () => {};
  onClose: () => void = () => {};

  @State private phase: CloudScreenPhase = CloudScreenPhase.Idle;
  @State private status: string = '';
  private visible: boolean = false;
  private closing: boolean = false;
  private flow: CloudScreenPublish | null = null;

  aboutToAppear(): void {
    this.visible = true;
    this.closing = false;
    this.navigation.bind(() => this.close());
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.navigation.bind(null);
    this.dispose();
  }

  private availabilityChanged(): void {
    if (!this.allowed || this.inBackground) this.close();
  }

  private canStart(): boolean { return this.visible && this.allowed && !this.inBackground; }

  private signIn(address: string, account: string, password: string): void {
    if (!this.canStart() || this.flow !== null || !address.trim() || !account.trim() || !password) return;
    this.status = '';
    const screen = new PresentationScreen();
    const capture: CloudScreenCapture = {
      start: (frame: (jpeg: ArrayBuffer) => void, stopped: (code: number) => void) => screen.start(frame, stopped),
      stop: () => screen.stop()
    };
    const flow = new CloudScreenPublish(cloudScreenConnection(), capture, (phase: CloudScreenPhase, reason: CloudScreenEnd) => {
      if (this.flow !== flow || !this.canStart()) return;
      if (phase === CloudScreenPhase.Closed) this.showFailure(reason);
      else {
        this.phase = phase;
        this.onModal(phase !== CloudScreenPhase.Waiting && phase !== CloudScreenPhase.Live);
      }
    });
    this.flow = flow;
    void flow.signIn(address, account, password);
  }

  private showFailure(reason: CloudScreenEnd): void {
    this.flow = null;
    this.phase = CloudScreenPhase.Idle;
    this.onModal(true);
    if (reason === CloudScreenEnd.Unauthorized) this.status = t('app.presentation.accessLost');
    else if (reason === CloudScreenEnd.Ended) this.status = t('app.presentation.ended');
    else if (reason === CloudScreenEnd.Timeout) this.status = t('app.presentation.timedOut');
    else if (reason === CloudScreenEnd.Capture) this.status = t('app.presentation.cloudScreenCaptureFailed');
    else this.status = t('app.presentation.cloudScreenPublishFailed');
  }

  private dispose(): void {
    const flow = this.flow;
    this.flow = null;
    void flow?.stop();
  }

  private close(): void {
    if (this.closing) return;
    this.closing = true;
    this.dispose();
    this.onClose();
  }

  @Builder
  private ChooseScreen() {
    Column({ space: 12 }) {
      Row({ space: 8 }) {
        PresentationBackButton({ dark: this.dark, onBack: () => this.close() })
        Text(t('app.presentation.cloud')).fontSize(19).fontWeight(FontWeight.Medium).layoutWeight(1)
          .fontColor(this.dark ? Color.White : '#172A40')
      }.width('100%')
      Text(t('app.presentation.mobileCloudScreenHint')).width('100%').fontSize(14)
        .fontColor(this.dark ? '#E2E8F0' : '#243850')
      Text(t('app.presentation.confirmPrivacy')).width('100%').fontSize(14)
        .fontColor(this.dark ? '#C4CCD9' : '#3F556F')
      Button(t('app.presentation.chooseScreen')).width('100%').constraintSize({ minHeight: 46 })
        .onClick(() => { if (this.canStart()) this.flow?.choose(t('app.presentation.screenShare')); })
    }.width('92%').constraintSize({ maxWidth: 480 }).padding(14).borderRadius(14)
      .backgroundColor(panelBackground(this.dark, false))
  }

  @Builder
  private StatusBar() {
    Stack({ alignContent: Alignment.TopStart }) {
      Row({ space: 8 }) {
        PresentationBackButton({ dark: true, onBack: () => this.close() })
        Text(t(this.phase === CloudScreenPhase.Live ? 'app.presentation.projecting' : 'app.presentation.noData'))
          .fontSize(13).fontWeight(FontWeight.Medium).fontColor(Color.White)
          .constraintSize({ maxWidth: this.viewWidth > 520 ? 220 : 100 }).maxLines(2)
          .textOverflow({ overflow: TextOverflow.Ellipsis })
        Button(t('app.presentation.stop'), { type: ButtonType.Normal })
          .fontSize(13).fontWeight(FontWeight.Medium).fontColor(Color.White)
          .constraintSize({ minWidth: 44, minHeight: 44, maxWidth: this.viewWidth > 520 ? 212 : 142 })
          .padding({ left: 10, right: 10 }).borderRadius(10).backgroundColor('#A62131').onClick(() => this.close())
      }.padding(4).borderRadius(13).backgroundColor('#F01B293B')
        .margin({ top: 6, left: 8 }).accessibilityGroup(false)
    }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
  }

  build() {
    if (this.phase === CloudScreenPhase.Waiting || this.phase === CloudScreenPhase.Live) {
      this.StatusBar()
    } else {
      Stack({ alignContent: Alignment.Center }) {
        Scroll() {
          Column() {
            if (this.phase === CloudScreenPhase.Ready) {
              this.ChooseScreen()
            } else {
              CloudPresentationLogin({ dark: this.dark, screen: true, status: this.status,
                busy: this.phase === CloudScreenPhase.SigningIn,
                onStart: (address: string, account: string, password: string) => this.signIn(address, account, password),
                onClose: () => this.close() })
            }
          }.width('100%').padding({ top: 8, bottom: 8 })
        }.width('100%').constraintSize({ maxHeight: '100%' }).scrollBar(BarState.Auto)
      }.width('100%').height('100%').backgroundColor('#70091420').onClick(() => {})
    }
  }
}
