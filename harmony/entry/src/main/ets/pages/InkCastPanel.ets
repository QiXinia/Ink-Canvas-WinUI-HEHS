import { picker, fileIo } from '@kit.CoreFileKit';
import { BusinessError } from '@kit.BasicServicesKit';
import { util } from '@kit.ArkTS';
import { common, abilityAccessCtrl } from '@kit.AbilityKit';
import { camera, cameraPicker } from '@kit.CameraKit';
import { scanBarcode, scanCore } from '@kit.ScanKit';
import { image } from '@kit.ImageKit';
import { InkDocument, InkStroke, identityMatrix, t } from '@inkcanvas/core';
import { InkController, sceneCommandForStroke } from '@inkcanvas/ink';
import { CanvasInkRenderer, readDocumentBuffer, writeDocumentBytes } from '@inkcanvas/platform';
import { INK_ACTION_LIMIT, InkAction, parseInkAction, captureInkAction, encodeInkAction, placeInkAction, pointCount } from './InkCastAction';
import { INKCAST_FILE_LIMIT, inkCastMediaType, inkCastMediaHeader, parseInkCastInvitation } from './InkCastWire';
import type { InkCastPageState, InkCastMediaPacket } from './InkCastWire';
import { INKCAST_STOP, InkCastForeground } from './InkCastPages';
import { InkCastTransport } from './InkCastTransport';
import { LivePaperPreview } from './LivePaperPreview';
import { ScanPreview } from './PaperScanModel';
import { inkCastPresentationPacket } from './InkCastPresentationWire';
import { PresentationScreen } from './PresentationScreen';
import { PresentationBackButton } from './PresentationBackButton';
import { validLabFrame } from './LabBridgeProtocol';
import type { LabFrame } from './LabBridgeProtocol';
import type { LabPresentationGrant } from './LabPresentationGrant';
import { EasyTierNetworkGuard, easyTierNetworks } from './EasyTierNetwork';
import type { EasyTierChoice } from './EasyTierRoutePolicy';

export class InkCastLabLink {
  private send: ((frame: LabFrame) => void) | null = null;
  private grant: LabPresentationGrant | null;
  private sequence: number = 0;
  constructor(grant: LabPresentationGrant | null = null) { this.grant = grant; }
  get valid(): boolean { return this.grant?.target === 'lab' && this.grant.valid; }
  bind(handler: ((frame: LabFrame) => void) | null): void { this.send = handler; }
  present(frame: LabFrame): void {
    if (this.send === null || this.grant === null || !this.grant.permits(frame) || frame.seq <= this.sequence) return;
    this.sequence = frame.seq;
    this.send(frame);
  }
}

@Component
export struct InkCastPanel {
  @Prop dark: boolean = false;
  @Prop viewWidth: number = 0;
  @Prop viewHeight: number = 0;
  @Prop @Watch('easyTierPermissionChanged') allowEasyTier: boolean = false;
  controller: InkController = new InkController();
  foreground: InkCastForeground = new InkCastForeground();
  onClose: () => void = () => {};
  onInsertStill: (page: ScanPreview) => Promise<boolean> = async () => false;
  presentationOnly: string = '';
  labFrame: LabFrame | null = null;
  labLink: InkCastLabLink = new InkCastLabLink();
  onLabReady: (link: InkCastLabLink) => void = () => {};
  onLabStopped: (link: InkCastLabLink) => void = () => {};
  @State private status: string = '';
  @State private busy: boolean = false;
  @State private summary: string = '';
  @State private pairing: boolean = false;
  @State private pairText: string = '';
  @State private peer: string = '';
  @State private sends: boolean = false;
  @State private number: string = '';
  @State private transferring: boolean = false;
  @State private pageMode: boolean = false;
  @State private mediaMode: boolean = false;
  @State private liveMode: boolean = false;
  @State private streaming: boolean = false;
  @State private presentationMode: string = '';
  @State private presenting: string = '';
  @State private projected: image.PixelMap | null = null;
  @State private paused: boolean = false;
  @State private screenStarted: boolean = false;
  @State private pageIndex: number = 0;
  @State private pageCount: number = 0;
  @State private pageBusy: boolean = false;
  @State private pageReady: boolean = false;
  @State private vpnMode: boolean = false;
  @State private vpnChoices: EasyTierChoice[] = [];
  @State private vpnIndex: number = -1;
  @State private vpnLoading: boolean = false;
  private pagesOnly: boolean = false;
  private chosenPresentation: string = '';
  private screen: PresentationScreen = new PresentationScreen();
  private previousProjectFrame: image.PixelMap | null = null;
  private projectionGeneration: number = 0;
  private transport: InkCastTransport | null = null;
  private expiresTimer: number = -1;
  private target: InkDocument | null = null;
  private layer: number = -1;
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private pending: InkAction | null = null;
  private dismissed: boolean = false;
  private vpnRequest: number = 0;
  private ability: common.Context | undefined = undefined;
  private stopForAbility: () => void = () => this.foreground.stop();
  private stopOnHide: () => void = () => {
    const pages = this.pageMode;
    this.stopPairing();
    if (pages && !this.dismissed) this.status = t('app.inkCast.pageEnded');
  };

  aboutToAppear(): void {
    this.ability = this.getUIContext().getHostContext() as common.Context;
    this.ability?.eventHub.on(INKCAST_STOP, this.stopForAbility);
    if (this.presentationOnly) this.openPairing(false, this.presentationOnly);
  }

  aboutToDisappear(): void {
    this.dismissed = true;
    this.pending = null;
    this.stopPairing();
    this.ability?.eventHub.off(INKCAST_STOP, this.stopForAbility);
    this.ability = undefined;
  }

  private easyTierPermissionChanged(): void {
    if (!this.allowEasyTier && this.vpnMode) this.stopPairing();
  }

  private stage(action: InkAction): void {
    this.pending = action;
    this.target = this.controller.Document;
    this.layer = this.controller.ActiveInkLayer;
    this.summary = t('app.inkCast.summary', action.Strokes.length, pointCount(action));
  }

  private preview(): void {
    const w = this.context.width;
    const h = this.context.height;
    if (this.pending === null || w < 1 || h < 1) return;
    const strokes = placeInkAction(this.pending, w, h, identityMatrix());
    this.context.clearRect(0, 0, w, h);
    CanvasInkRenderer.drawCommands(this.context, strokes.map((stroke: InkStroke) => sceneCommandForStroke(stroke)));
  }

  private clearPreview(): void {
    this.pending = null;
    this.target = null;
    this.summary = '';
    this.status = '';
  }

  private async chooseTemplate(): Promise<void> {
    if (this.busy) return;
    this.busy = true;
    this.clearPreview();
    try {
      const paths = await new picker.DocumentViewPicker().select({ maxSelectNumber: 1, fileSuffixFilters: ['.json'] });
      if (this.dismissed || paths.length === 0) return;
      const file = await fileIo.open(paths[0], fileIo.OpenMode.READ_ONLY);
      let text = '';
      try {
        const size = (await fileIo.stat(file.fd)).size;
        if (size > INK_ACTION_LIMIT || size <= 0) throw new Error('InkCast');
        const data = await readDocumentBuffer(file.fd, size, 'InkCast');
        text = util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(new Uint8Array(data));
      } finally {
        await fileIo.close(file);
      }
      if (this.dismissed) return;
      this.stage(parseInkAction(text));
    } catch {
      if (!this.dismissed) this.status = t('app.inkCast.invalid');
    } finally {
      if (!this.dismissed) this.busy = false;
    }
  }

  private exportText(): string | null {
    const source = this.controller.HasSelection ? this.controller.Selection :
      this.controller.Document.Strokes.filter((s: InkStroke): boolean => s.InkLayerIndex === this.controller.ActiveInkLayer);
    if (source.length === 0) {
      this.status = t('app.inkCast.empty');
      return null;
    }
    try {
      return encodeInkAction(captureInkAction(source));
    } catch {
      this.status = t('app.inkCast.invalid');
      return null;
    }
  }

  private async exportTemplate(): Promise<void> {
    if (this.busy) return;
    this.clearPreview();
    const text = this.exportText();
    if (text === null) return;
    this.busy = true;
    try {
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: ['InkCanvas.inkaction.json'] });
      if (this.dismissed || paths.length === 0) return;
      await writeDocumentBytes(paths[0], util.TextEncoder.create('utf-8').encodeInto(text));
      if (!this.dismissed) this.status = t('app.inkCast.file') + t('dialogs.roster.savedSuffix');
    } catch {
      if (!this.dismissed) this.status = t('dialogs.toast.saveFailed');
    } finally {
      if (!this.dismissed) this.busy = false;
    }
  }

  private insertTemplate(): void {
    if (this.busy || this.pending === null) return;
    if (this.target !== this.controller.Document || this.layer !== this.controller.ActiveInkLayer) {
      this.status = t('app.construction.nothingToInsert');
      return;
    }
    try {
      const strokes = placeInkAction(this.pending, this.viewWidth, this.viewHeight, this.controller.ViewTransform);
      if (this.controller.InsertStrokes(strokes, t('app.inkCast.file'))) {
        this.clearPreview();
        this.onClose();
      } else {
        this.status = t('app.construction.nothingToInsert');
      }
    } catch {
      this.status = t('app.inkCast.invalid');
    }
  }

  private clearTicket(): void {
    if (this.expiresTimer >= 0) clearTimeout(this.expiresTimer);
    this.expiresTimer = -1;
    this.pairText = '';
  }

  private stopPairing(): void {
    const wasLab = this.presentationOnly === 'lab' && this.pairing;
    this.foreground.release(this.stopOnHide);
    this.clearTicket();
    this.pairing = false;
    this.transferring = false;
    this.number = '';
    this.peer = '';
    this.pageMode = false;
    this.mediaMode = false;
    this.liveMode = false;
    this.streaming = false;
    this.presenting = '';
    this.clearProjectedFrame();
    this.presentationMode = '';
    this.chosenPresentation = '';
    this.screenStarted = false;
    this.paused = false;
    this.screen.stop();
    this.labLink.bind(null);
    this.pagesOnly = false;
    this.pageIndex = 0;
    this.pageCount = 0;
    this.pageBusy = false;
    this.pageReady = false;
    this.vpnRequest++;
    this.vpnMode = false;
    this.vpnChoices = [];
    this.vpnIndex = -1;
    this.vpnLoading = false;
    this.transport?.close();
    this.transport = null;
    this.busy = false;
    this.status = '';
    if (wasLab) this.onLabStopped(this.labLink);
  }

  private closePanel(): void {
    if (this.presentationOnly === 'lab' && !this.pairing) this.onLabStopped(this.labLink);
    this.stopPairing();
    if (this.presentationOnly !== 'lab') this.onClose();
  }

  private openPairing(pages: boolean, presentation: string = ''): void {
    this.clearPreview();
    this.pagesOnly = pages;
    this.pageMode = pages;
    this.chosenPresentation = presentation;
    this.presentationMode = '';
    this.pairing = true;
  }

  private updatePairing(value: string): void {
    this.clearTicket();
    this.status = '';
    this.pairText = value.length <= 2048 ? value : '';
    this.peer = '';
    this.pageMode = this.pagesOnly;
    this.mediaMode = false;
    this.liveMode = false;
    this.presentationMode = '';
    if (value.length === 0 || (this.vpnMode && this.vpnIndex < 0)) return;
    try {
      const peer = parseInkCastInvitation(value, Date.now(), this.vpnMode);
      if ((this.pagesOnly && !peer.pages) || (peer.presentation ?? '') !== this.chosenPresentation) {
        throw new Error('Unexpected InkCast presentation mode');
      }
      this.peer = peer.address + ':' + peer.port.toString();
      this.sends = peer.sends;
      this.pageMode = peer.pages;
      this.mediaMode = peer.media === true;
      this.liveMode = peer.live === true;
      this.presentationMode = peer.presentation ?? '';
      this.expiresTimer = setTimeout(() => {
        this.clearTicket();
        this.peer = '';
        this.status = t('app.inkCast.expired');
      }, Math.max(1, peer.expires - Date.now()));
    } catch {
      this.status = t('app.inkCast.failed');
    }
  }

  private changeRoute(useVpn: boolean): void {
    if (this.transferring || this.busy || (useVpn && !this.allowEasyTier)) return;
    this.vpnMode = useVpn;
    this.vpnChoices = [];
    this.vpnIndex = -1;
    this.updatePairing('');
    if (useVpn) void this.refreshVpn();
    else {
      this.vpnLoading = false;
      this.vpnRequest++;
    }
  }

  private async refreshVpn(): Promise<void> {
    if (this.vpnLoading) return;
    const revision = ++this.vpnRequest;
    this.vpnLoading = true;
    try {
      const choices = await easyTierNetworks();
      if (this.dismissed || this.vpnRequest !== revision || !this.vpnMode || !this.pairing) return;
      this.vpnChoices = choices;
      this.vpnIndex = -1;
      this.updatePairing('');
    } finally {
      if (this.vpnRequest === revision) this.vpnLoading = false;
    }
  }

  private async scan(): Promise<void> {
    if (this.busy) return;
    this.updatePairing('');
    this.busy = true;
    try {
      const context = this.getUIContext().getHostContext() as common.Context;
      const result = await scanBarcode.startScanForResult(context, {
        scanTypes: [scanCore.ScanType.QR_CODE], enableMultiMode: false, enableAlbum: false
      });
      if (!this.dismissed && this.pairing) this.updatePairing(result.originalValue);
    } catch (error) {
      if (!this.dismissed && (error as BusinessError).code !== 1000500002) this.status = t('app.inkCast.failed');
    } finally {
      if (!this.dismissed) this.busy = false;
    }
  }

  private async chooseMedia(takePhoto: boolean): Promise<void> {
    if (this.busy || !this.mediaMode || !this.pairText) return;
    const code = this.pairText;
    this.busy = true;
    let file: fileIo.File | null = null;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      let uri: string = '';
      if (takePhoto) {
        const shot = await cameraPicker.pick(context, [cameraPicker.PickerMediaType.PHOTO],
          { cameraPosition: camera.CameraPosition.CAMERA_POSITION_UNSPECIFIED });
        if (shot.resultCode === 0) uri = shot.resultUri;
      } else {
        const options = new picker.DocumentSelectOptions();
        options.maxSelectNumber = 1;
        options.fileSuffixFilters = ['PNG, JPEG, PDF|.png,.jpg,.jpeg,.pdf'];
        const files = await new picker.DocumentViewPicker(context).select(options);
        if (files.length > 0) uri = files[0];
      }
      if (!uri || this.dismissed || this.pairText !== code) return;
      file = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
      const size = (await fileIo.stat(file.fd)).size;
      if (size <= 0 || size > INKCAST_FILE_LIMIT) throw new Error('InkCast file size exceeded');
      const bytes = await readDocumentBuffer(file.fd, size, t('app.inkCast.invalid'));
      const kind = inkCastMediaType(new Uint8Array(bytes));
      if (kind === 0) throw new Error('Unsupported InkCast file');
      let name = takePhoto ? 'Photo.jpg' : 'Document' + (kind === 1 ? '.jpg' : kind === 2 ? '.png' : '.pdf');
      if (!takePhoto) {
        const parts = uri.split(/[?#]/)[0].split('/');
        let leaf = parts[parts.length - 1];
        try { leaf = decodeURIComponent(leaf); } catch {}
        leaf = leaf.replace(/[\u0000-\u001f\u007f-\u009f/\\:\u202a-\u202e\u2066-\u2069]/g, '').trim().slice(0, 60);
        if (leaf !== '' && leaf !== '.' && leaf !== '..') name = leaf;
      }
      const label = new util.TextEncoder().encodeInto(name);
      if (!this.dismissed && this.pairText === code) {
        this.busy = false;
        this.transfer({ header: inkCastMediaHeader(kind, label, bytes.byteLength), bytes });
      }
    } catch {
      if (!this.dismissed && this.pairing) this.status = t('app.inkCast.invalid');
    } finally {
      if (file !== null) { try { await fileIo.close(file); } catch {} }
      if (!this.transferring) this.busy = false;
    }
  }

  private async startLive(): Promise<void> {
    if (this.busy || !this.pairText || !this.liveMode) return;
    this.busy = true;
    const code = this.pairText;
    try {
      const result = await abilityAccessCtrl.createAtManager().requestPermissionsFromUser(
        this.getUIContext().getHostContext() as common.UIAbilityContext, ['ohos.permission.CAMERA']);
      if (this.dismissed || this.pairText !== code) return;
      if (result.authResults[0] !== 0) this.status = t('app.scan.cameraDenied');
      else {
        this.busy = false;
        this.transfer();
      }
    } catch {
      if (!this.dismissed) this.status = t('app.inkCast.failed');
    } finally { if (!this.transferring) this.busy = false; }
  }

  private transfer(media: InkCastMediaPacket | null = null): void {
    if (this.busy || this.pairText.length === 0) return;
    this.status = '';
    try {
      const route = this.vpnMode ? this.vpnChoices[this.vpnIndex] : null;
      if (this.vpnMode && (!this.allowEasyTier || route === undefined)) {
        this.status = t('app.easyTier.mobileChooseTunnel');
        return;
      }
      const invitation = parseInkCastInvitation(this.pairText, Date.now(), this.vpnMode);
      if (invitation.pages !== this.pageMode || (invitation.media === true) !== (media !== null) ||
        (invitation.presentation ?? '') !== this.chosenPresentation) {
        throw new Error('Invalid InkCast mode');
      }
      const outgoing = invitation.sends ? this.exportText() : '';
      if (outgoing === null) return;
      const labLink = this.labLink;
      const labFrame = this.labFrame;
      if (invitation.presentation === 'lab' && (!labLink.valid || labFrame === null)) return;
      // ScanKit may hide the host while reading a code. Bind the foreground
      // stop hook only once the user actually starts the authenticated session.
      this.foreground.bind(this.stopOnHide);
      this.transferring = true;
      this.busy = true;
      this.clearTicket();
      let approved = false;
      const client = new InkCastTransport(invitation, outgoing,
        (number: string) => { if (!this.dismissed && this.transferring && this.transport === client) this.number = number; },
        (ok: boolean, action: InkAction | null) => {
          if (this.dismissed || !this.transferring || this.transport !== client) return;
          const controlled = this.pageIndex > 0;
          const wasLive = this.streaming;
          const wasPresentation = this.presenting.length > 0;
          this.transport = null;
          this.stopPairing();
          if (wasLive) this.status = t('app.inkCast.liveEnded');
          else if (wasPresentation) this.status = t('app.presentation.ended');
          else if (controlled) this.status = t('app.inkCast.pageEnded');
          else if (media !== null && ok) this.status = t('app.inkCast.receivedMedia');
          else if (!ok) this.status = t('app.inkCast.failed');
          else if (action === null) this.status = t('app.inkCast.sent');
          else this.stage(action);
        },
        (state: InkCastPageState, enabled: boolean) => {
          if (this.dismissed || !this.transferring || !this.pageMode || this.transport !== client) return;
          this.number = '';
          this.pageIndex = state.index;
          this.pageCount = state.count;
          this.pageBusy = state.busy;
          this.pageReady = enabled;
        }, () => {
          if (this.dismissed || !this.transferring || this.transport !== client) return;
          approved = true;
          this.number = '';
          if (invitation.live) this.streaming = true;
          if (invitation.presentation === 'screen') this.startScreenPresentation();
          if (invitation.presentation === 'project') this.presenting = 'project';
          if (invitation.presentation === 'lab') {
            if (!labLink.valid || labFrame === null) { this.stopPairing(); return; }
            this.presenting = 'lab';
            labLink.bind((frame: LabFrame) => {
              if (this.transport === client) this.presentLab(frame);
            });
            labLink.present(labFrame);
            this.onLabReady(labLink);
          }
          if (media !== null) void this.transport?.present(media);
        }, (bytes: ArrayBuffer): Promise<void> => this.showProjectedFrame(bytes),
        route === undefined || route === null ? null : new EasyTierNetworkGuard(route, invitation.address), () => {
          if (!this.dismissed) this.status = t(approved ? 'app.easyTier.routeLost' : 'app.easyTier.mobileRouteMismatch');
        });
      this.transport = client;
      void client.connect();
    } catch {
      this.stopPairing();
      this.status = t('app.inkCast.failed');
    }
  }

  private clearProjectedFrame(): void {
    this.projectionGeneration++;
    const current = this.projected;
    const previous = this.previousProjectFrame;
    this.projected = null;
    this.previousProjectFrame = null;
    void current?.release().catch(() => {});
    void previous?.release().catch(() => {});
  }

  private async showProjectedFrame(bytes: ArrayBuffer): Promise<void> {
    if (this.dismissed || !this.transferring || this.presenting !== 'project') return;
    const generation = this.projectionGeneration;
    const source = image.createImageSource(bytes);
    let pixels: image.PixelMap | null = null;
    try {
      pixels = await source.createPixelMap();
      if (this.dismissed || generation !== this.projectionGeneration) return;
      const obsolete = this.previousProjectFrame;
      this.previousProjectFrame = this.projected;
      this.projected = pixels;
      pixels = null;
      try { await obsolete?.release(); } catch {}
    } finally {
      try { await pixels?.release(); } catch {}
      try { await source.release(); } catch {}
    }
  }

  @Builder
  private PairingRoute() {
    Text(t('app.easyTier.route')).width('100%').fontSize(13).fontColor(this.dark ? '#CBD5E1' : '#475569')
    Row({ space: 8 }) {
      Button(t('app.easyTier.lan'), { type: ButtonType.Normal }).height(44).layoutWeight(1).enabled(!this.busy)
        .backgroundColor(!this.vpnMode ? '#FF0067C0' : '#52647586').fontColor(Color.White)
        .accessibilitySelected(!this.vpnMode).onClick(() => this.changeRoute(false))
      Button('EasyTier', { type: ButtonType.Normal }).height(44).layoutWeight(1).enabled(!this.busy)
        .backgroundColor(this.vpnMode ? '#FF0067C0' : '#52647586').fontColor(Color.White)
        .accessibilitySelected(this.vpnMode).onClick(() => this.changeRoute(true))
    }.width('100%')
    if (this.vpnMode) {
      Text(t(this.vpnChoices.length || this.vpnLoading ? 'app.easyTier.mobileChooseTunnel' : 'app.easyTier.mobileNoTunnel'))
        .width('100%').fontSize(13).fontColor(this.dark ? '#CBD5E1' : '#475569')
      ForEach(this.vpnChoices, (choice: EasyTierChoice, index: number) => {
        Button(choice.interfaceName + ' · ' + choice.local.address + '/' + choice.local.prefix, { type: ButtonType.Normal })
          .width('100%').height(44).enabled(!this.busy && !this.vpnLoading)
          .backgroundColor(this.vpnIndex === index ? '#FF0067C0' : '#52647586').fontColor(Color.White)
          .accessibilitySelected(this.vpnIndex === index).onClick(() => {
            this.vpnIndex = index;
            this.updatePairing('');
          })
      }, (choice: EasyTierChoice) => choice.netId + '/' + choice.local.address + '/' + choice.local.prefix)
      Button(t('modules.library.window.refresh')).width('100%').height(44).enabled(!this.vpnLoading && !this.busy)
        .onClick(() => { void this.refreshVpn(); })
    }
  }

  private startScreenPresentation(): void {
    this.presenting = 'screen';
    this.screenStarted = false;
    if (!this.screen.start((bytes: ArrayBuffer) => {
      if (this.presenting !== 'screen') return;
      this.screenStarted = true;
      void this.transport?.present(inkCastPresentationPacket(5, bytes));
    }, (_code: number) => {
      this.stopPairing();
      this.status = t('app.presentation.captureUnavailable');
    })) {
      this.stopPairing();
      this.status = t('app.presentation.captureUnavailable');
    }
  }

  private presentLab(frame: LabFrame): void {
    if (this.presenting !== 'lab' || !validLabFrame(frame)) return;
    const bytes = util.TextEncoder.create('utf-8').encodeInto(JSON.stringify(frame));
    try { void this.transport?.present(inkCastPresentationPacket(6, bytes.buffer)); } catch {}
  }

  private pairingTitle(): string {
    switch (this.chosenPresentation || this.presentationOnly) {
      case 'screen': return t('app.presentation.screenShare');
      case 'project': return t('app.presentation.viewWindows');
      case 'lab': return t('app.presentation.labTitle');
      default: return t(this.pageMode ? 'app.inkCast.pages' : 'app.inkCast.title');
    }
  }

  @Builder
  private PairingControls() {
    Text(t(this.chosenPresentation === 'screen' ? 'app.presentation.mobileScreenHint' :
      this.chosenPresentation === 'project' ? 'app.presentation.mobileProjectHint' :
      this.chosenPresentation === 'lab' ? 'app.presentation.mobileLabHint' : this.mediaMode || this.liveMode ? 'app.inkCast.mediaHint' :
      this.pageMode ? 'app.inkCast.pageHint' : 'app.inkCast.pairHint')).width('100%')
      .fontSize(14).fontColor(this.dark ? '#CBD5E1' : '#475569')
    if (!this.transferring) {
      if (this.allowEasyTier) this.PairingRoute()
      if (canIUse('SystemCapability.Multimedia.Scan.ScanBarcode')) {
        Button(t('app.inkCast.scan')).width('100%').enabled(!this.busy && (!this.vpnMode || this.vpnIndex >= 0))
          .onClick(() => { void this.scan(); })
      }
      TextInput({ text: this.pairText, placeholder: t('app.inkCast.pastePair') })
        .type(InputType.Password).enableAutoFill(false).maxLength(2048).width('100%')
        .enabled(!this.busy && (!this.vpnMode || this.vpnIndex >= 0))
        .onChange((value: string) => { this.updatePairing(value); })
    }
    if (this.peer.length > 0) {
      Text(this.peer).width('100%').fontColor(this.dark ? Color.White : Color.Black)
      if (!this.transferring && this.mediaMode) {
        Button(t('app.inkCast.chooseMedia')).width('100%').enabled(!this.busy)
          .onClick(() => { void this.chooseMedia(false); })
        Button(t('app.inkCast.takeMedia')).width('100%').enabled(!this.busy)
          .onClick(() => { void this.chooseMedia(true); })
      } else if (!this.transferring && this.liveMode) {
        Button(t('app.inkCast.liveStart')).width('100%').enabled(!this.busy)
          .onClick(() => { void this.startLive(); })
      } else if (!this.transferring) {
        Button(this.presentationMode ? t('app.presentation.start') : this.pageMode ? t('app.inkCast.pageConnect') :
          this.sends ? t('controls.assistant.send') : t('app.inkCast.receive'))
          .width('100%').enabled(!this.busy).onClick(() => { this.transfer(); })
      }
    }
    if (this.number.length > 0) {
      Text(this.number).fontSize(34).fontWeight(FontWeight.Medium).fontColor(this.dark ? Color.White : Color.Black)
      Text(this.pageMode ? t('app.inkCast.pageVerify') : t('app.inkCast.verify'))
        .width('100%').fontColor(this.dark ? '#CBD5E1' : '#475569')
    }
  }

  @Builder
  private TurnButton(step: number, label: string) {
    Button({ type: ButtonType.Normal }) {
      Text(label).fontWeight(FontWeight.Medium).fontColor(step > 0 || this.dark ? Color.White : '#17365E')
        .minFontSize(13).maxFontSize(21).maxLines(2).textAlign(TextAlign.Center).padding(8)
    }.borderRadius(16).layoutWeight(1).height(this.viewHeight < 440 ? 62 : this.viewWidth < 600 ? 96 : 80)
      .backgroundColor(step > 0 ? '#195FCA' : this.dark ? '#35435B' : '#E4EEFD')
      .enabled(this.pageReady && !this.pageBusy && (step < 0 ? this.pageIndex > 1 : this.pageIndex < this.pageCount))
      .accessibilityText(label)
      .onClick(() => { this.transport?.move(step); })
  }

  @Builder
  private PageControls() {
    Text(this.pageIndex.toString() + ' / ' + this.pageCount.toString()).fontWeight(FontWeight.Medium)
      .width('100%').minFontSize(20).maxFontSize(this.viewHeight < 440 ? 34 : 66).maxLines(1)
      .textAlign(TextAlign.Center).fontColor(this.dark ? Color.White : '#172033')
    Row({ space: 12 }) {
      this.TurnButton(-1, t('board.toolbar.previousPage'))
      this.TurnButton(1, t('board.toolbar.nextPage'))
    }.width('100%')
    if (this.pageBusy) {
      Row({ space: 8 }) {
        Text(t('app.inkCast.pageBusy')).fontSize(15).fontColor(this.dark ? '#FED7AA' : '#9A3412').layoutWeight(1)
        Button(t('modules.library.window.refresh')).enabled(this.pageReady)
          .onClick(() => { this.transport?.move(0); })
      }.width('100%')
    }
    Text(this.peer).fontSize(13).fontColor(this.dark ? '#CBD5E1' : '#475569')
  }

  @Builder
  private PresentationControls() {
    Row({ space: 8 }) {
      PresentationBackButton({ dark: this.dark, onBack: () => this.closePanel() })
      Text(t(this.presenting === 'screen' ? 'app.presentation.screenShare' : 'app.presentation.viewWindows'))
        .layoutWeight(1).fontSize(18).fontWeight(FontWeight.Medium).fontColor(this.dark ? Color.White : '#172033')
        .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      if (this.presenting === 'screen' && this.screenStarted && this.viewWidth >= 500) {
        this.PauseScreen()
      }
      Button(t('app.presentation.stop'))
        .constraintSize({ minHeight: 44, maxWidth: this.viewWidth < 500 ? 136 : 200 })
        .onClick(() => this.stopPairing())
    }.width('100%')
    if (this.presenting === 'screen' && this.screenStarted && this.viewWidth < 500) {
      this.PauseScreen()
    }
    if (this.presenting === 'project') {
      if (this.projected !== null) {
        Image(this.projected).width('100%').layoutWeight(1).objectFit(ImageFit.Contain)
          .accessibilityText(t('app.presentation.viewWindows'))
      } else {
        Text(t('app.presentation.noData')).fontSize(15).fontColor(this.dark ? '#CBD5E1' : '#475569')
          .width('100%').layoutWeight(1).textAlign(TextAlign.Center)
      }
    } else {
      Text(t(this.paused ? 'app.presentation.paused' : this.screenStarted ? 'app.presentation.projecting' :
        'app.presentation.chooseScreen')).fontSize(15).fontColor(this.dark ? '#CBD5E1' : '#475569').width('100%')
    }
  }

  @Builder
  private PauseScreen() {
    Button(t(this.paused ? 'app.presentation.resume' : 'app.presentation.pause'))
      .constraintSize({ minHeight: 44, maxWidth: 200 }).onClick(() => {
        this.paused = !this.paused;
        this.screen.setPaused(this.paused);
      })
  }

  build() {
    Column({ space: 12 }) {
      if (this.presenting === 'screen' || this.presenting === 'project') {
        this.PresentationControls()
      } else if (this.streaming) {
        LivePaperPreview({ viewportWidth: this.viewWidth, viewportHeight: this.viewHeight,
          streamFrames: true, allowInsert: true, onStop: () => this.closePanel(),
          onInsert: async (page: ScanPreview): Promise<boolean> => {
            if (!await this.onInsertStill(page)) return false;
            this.onClose();
            return true;
          },
          onLiveFrame: (bytes: ArrayBuffer) => {
            void this.transport?.present({ header: inkCastMediaHeader(4, new Uint8Array(0), bytes.byteLength), bytes });
          }
        })
      } else {
      Row({ space: 8 }) {
        PresentationBackButton({ dark: this.dark, onBack: () => this.closePanel() })
        Text(this.pairingTitle()).fontSize(18).fontWeight(FontWeight.Medium)
          .fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1).maxLines(2)
          .textOverflow({ overflow: TextOverflow.Ellipsis })
        if (this.pairing || this.pageIndex > 0) {
          Button(this.pageIndex > 0 ? t('controls.desktopMcp.disconnect') : t('app.inkCast.stop'))
            .constraintSize({ minHeight: 44, maxWidth: 136 }).onClick(() => this.stopPairing())
        }
      }.width('100%')
      Scroll() {
        Column({ space: 10 }) {
          if (this.pageIndex > 0) {
            this.PageControls()
          } else if (this.pairing) {
            this.PairingControls()
          } else if (this.summary.length > 0) {
            Text(this.summary).width('100%').fontColor(this.dark ? Color.White : Color.Black)
            Canvas(this.context).width('100%').height(Math.max(100, Math.min(190, this.viewHeight * 0.24)))
              .backgroundColor('#FFFDFCF9').borderRadius(10)
              .onReady(() => this.preview()).onAreaChange(() => this.preview())
            Button(t('app.construction.insertBoard')).width('100%').enabled(!this.busy)
              .onClick(() => { this.insertTemplate(); })
            Button(t('dialogs.common.cancel')).width('100%').onClick(() => { this.clearPreview(); })
          } else {
            Button(t('app.inkCast.pages')).width('100%').height(50).enabled(!this.busy)
              .onClick(() => { this.openPairing(true); })
            Text(t('app.inkCast.notice')).width('100%').fontSize(14).fontColor(this.dark ? '#CBD5E1' : '#475569')
            Button(t('app.inkCast.pair')).width('100%').enabled(!this.busy)
              .onClick(() => { this.openPairing(false); })
            Button(t('app.inkCast.sendMedia')).width('100%').enabled(!this.busy)
              .onClick(() => { this.openPairing(false); })
            if (this.screen.available()) {
              Button(t('app.presentation.screenShare')).width('100%').enabled(!this.busy)
                .onClick(() => { this.openPairing(false, 'screen'); })
            }
            Button(t('app.presentation.viewWindows')).width('100%').enabled(!this.busy)
              .onClick(() => { this.openPairing(false, 'project'); })
            Button(t('dialogs.common.import') + ' · .inkaction.json').width('100%')
              .enabled(!this.busy).onClick(() => { void this.chooseTemplate(); })
            Button(t('app.inkCast.export')).width('100%').enabled(!this.busy)
              .onClick(() => { void this.exportTemplate(); })
          }
          if (this.status.length > 0) {
            Text(this.status).width('100%').fontColor(this.dark ? '#CBD5E1' : '#475569')
          }
        }.width('100%')
      }.constraintSize({ maxHeight: Math.max(100, this.viewHeight * 0.84 - 80) })
      }
    }.width(this.streaming || this.presenting === 'project' ? '100%' : '92%')
      .height(this.streaming || this.presenting === 'project' ? '100%' : undefined)
      .constraintSize({ maxWidth: this.streaming || this.presenting === 'project' ? this.viewWidth : 500 })
      .padding(this.streaming ? 0 : 16).borderRadius(this.streaming ? 0 : 18)
      .backgroundColor(this.dark ? '#20242D' : '#FFFFFF')
  }
}
