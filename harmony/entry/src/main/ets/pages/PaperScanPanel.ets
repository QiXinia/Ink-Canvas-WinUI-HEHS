// @parity src/InkCanvas.Modules.Visualizer/VisualizerWindow.cs
import { LivePaperPreview, PaperPreviewNavigation } from './LivePaperPreview';
import { common } from '@kit.AbilityKit';
import { deviceInfo } from '@kit.BasicServicesKit';
import { camera, cameraPicker } from '@kit.CameraKit';
import { picker } from '@kit.CoreFileKit';
import { util } from '@kit.ArkTS';
import { DocumentScanner, DocType, FilterId, SaveOption, ShootingMode } from '@kit.VisionKit';
import { t } from '@inkcanvas/core';
import { ToolbarGlyph, WindowsGlyph, panelBackground } from '@inkcanvas/controls';
import { readBoardPhoto, writeDocumentBytes } from '@inkcanvas/platform';
import { SCAN_FILTERS } from './OfficeContract';
import { OfficePageSource } from './OfficePageSource';
import type { VisualizerPackage } from './VisualizerPackage';
import { ScanPreview, SCAN_PAGE_LIMIT, fullSheet, validSheet, pickCorner, moveCorner,
  scanPagesFit, saveScanPage, reorderScan, comparisonPages, selectComparisonPage } from './PaperScanModel';

@Component
export struct PaperScanPanel {
  @Prop dark: boolean = false;
  @Prop viewportWidth: number = 800;
  @Prop viewportHeight: number = 600;
  @Prop @Watch('goBack') back: number = 0;
  @Prop inBackground: boolean = false;
  @Prop allowAutomatic: boolean = true;
  @Prop allowLiveShare: boolean = true;
  cameraFirst: boolean = false;
  visualizerPackage: VisualizerPackage | null = null;
  @Link gallery: ScanPreview[];
  renderer: OfficePageSource = new OfficePageSource();
  mountRenderer: () => (() => void) = () => () => {};
  onClose: () => void = () => {};
  onShare: () => void = () => {};
  onInsert: (pages: ScanPreview[], asPages: boolean) => Promise<boolean> = async () => false;
  @State private busy: boolean = false;
  @State private live: boolean = false;
  @State private automatic: boolean = false;
  @State private source: ScanPreview | null = null;
  @State private output: ScanPreview | null = null;
  @State private corners: number[] = [];
  @State private marking: number = -1;
  @State private dragging: number = -1;
  @State private filter: number = 1;
  @State private turns: number = 0;
  @State private mirror: boolean = false;
  @State private selected: number = -1;
  @State private editing: number = -1;
  @State private comparison: number[] = [];
  @State private slot: number = 0;
  private attached: boolean = true;
  private cameraEntry: boolean = false;
  private liveNavigation: PaperPreviewNavigation = new PaperPreviewNavigation();
  private releaseRenderer: (() => void) | null = null;
  private pointer: number = -1;
  private canAutoScan: boolean = (deviceInfo.deviceType === 'phone' || deviceInfo.deviceType === 'tablet') &&
    canIUse('SystemCapability.AI.Component.DocScan');

  aboutToAppear(): void {
    this.cameraEntry = this.cameraFirst;
    this.live = this.cameraFirst;
  }

  aboutToDisappear(): void {
    this.attached = false;
    this.automatic = false;
    const release = this.releaseRenderer;
    this.releaseRenderer = null;
    if (release !== null) void this.renderer.closeScan().catch(() => {}).finally(release);
  }

  private scanRenderer(): OfficePageSource {
    if (!this.attached) throw new Error(t('app.office.requestNotSubmitted'));
    if (this.releaseRenderer === null) this.releaseRenderer = this.mountRenderer();
    return this.renderer;
  }

  private notify(message: string): void {
    try { this.getUIContext().getPromptAction().showToast({ message }); } catch {}
  }

  private goBack(): void {
    if (this.busy) return;
    if (this.live) {
      if (this.liveNavigation.back()) return;
      this.closeLivePreview();
      return;
    }
    if (this.automatic) {
      this.automatic = false;
      return;
    }
    if (this.comparison.length > 0) {
      this.showGallery(this.comparison[this.slot]);
      return;
    }
    if (this.editing >= 0) {
      this.showGallery(this.editing);
      return;
    }
    this.onClose();
  }

  private closeLivePreview(): void {
    this.live = false;
    if (this.cameraEntry) this.onClose();
  }

  private async perform(action: () => Promise<void>): Promise<void> {
    if (this.busy || !this.attached) return;
    this.busy = true;
    try { await action(); }
    catch (e) {
      if (this.attached) this.notify((e as Error).message || t('dialogs.toast.readPaperPhotoFailed'));
    } finally { this.busy = false; }
  }

  private showSource(value: ScanPreview, editing: number = -1): void {
    this.editing = editing;
    this.comparison = [];
    this.pointer = -1;
    this.source = value;
    this.output = null;
    this.corners = validSheet(value.corners) ? value.corners.slice() : fullSheet();
    this.dragging = -1;
    this.marking = -1;
    this.turns = 0;
    this.mirror = false;
    this.selected = -1;
  }

  private async choose(capture: boolean): Promise<void> {
    let uris: string[] = [];
    if (capture) {
      const shot = await cameraPicker.pick(this.getUIContext().getHostContext() as common.UIAbilityContext,
        [cameraPicker.PickerMediaType.PHOTO], { cameraPosition: camera.CameraPosition.CAMERA_POSITION_UNSPECIFIED });
      if (shot.resultCode === 0 && shot.resultUri) uris = [shot.resultUri];
    } else {
      const result = await new picker.PhotoViewPicker().select({
        MIMEType: picker.PhotoViewMIMETypes.IMAGE_TYPE, maxSelectNumber: Math.max(1, SCAN_PAGE_LIMIT - this.gallery.length)
      });
      uris = result.photoUris;
    }
    if (uris.length === 1) this.showSource(await this.scanRenderer().openScan(uris[0]));
    else if (uris.length > 1) await this.importBatch(uris, false);
  }

  private async importBatch(uris: string[], corrected: boolean): Promise<void> {
    if (!uris.length || this.gallery.length + uris.length > SCAN_PAGE_LIMIT) {
      throw new Error(t('modules.pdf.pageRange.exceedsCapacity'));
    }
    const next = this.gallery.slice();
    // The renderer holds only one source. Never reuse a previous preview if the batch fails.
    this.source = null;
    this.output = null;
    this.selected = -1;
    this.editing = -1;
    for (const uri of uris) {
      if (!this.attached) return;
      if (corrected) {
        const page = await readBoardPhoto(uri, 1920, 6 * 1024 * 1024);
        if (page.type !== 'image/jpeg') throw new Error(t('dialogs.toast.readPaperPhotoFailed'));
        next.push({ encoded: page.data, width: page.width, height: page.height, corners: fullSheet() });
      } else {
        const renderer = this.scanRenderer();
        const preview = await renderer.openScan(uri);
        if (!this.attached) return;
        next.push(await renderer.renderScan(preview.corners, this.filter));
      }
      next[next.length - 1].galleryId = util.generateRandomUUID();
      if (!scanPagesFit(next)) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
    }
    if (!this.attached) return;
    this.gallery = next;
    this.showGallery(next.length - 1);
  }

  private scannerResult(code: number, saveType: SaveOption, uris: string[]): void {
    if (!this.automatic || !this.attached) return;
    this.automatic = false;
    if (code === -1) return;
    if (code === 200 && saveType === SaveOption.JPG && uris.length > 0) {
      void this.perform(() => this.importBatch(uris, true));
    } else {
      this.notify(t('dialogs.toast.readPaperPhotoFailed'));
    }
  }

  private async correct(turns: number, mirror: boolean, filter: number): Promise<void> {
    if (!validSheet(this.corners)) throw new Error(t('modules.other.visualizer.export.cornerInvalid'));
    const result = await this.scanRenderer().renderScan(this.corners, filter, turns, mirror);
    this.turns = turns;
    this.mirror = mirror;
    this.filter = filter;
    this.output = result;
  }

  private savePhoto(replace: number): void {
    if (this.busy || this.output === null || this.selected >= 0 || this.comparison.length) return;
    const page: ScanPreview = { encoded: this.output.encoded, width: this.output.width, height: this.output.height,
      corners: this.output.corners, galleryId: util.generateRandomUUID() };
    const next = saveScanPage(this.gallery, page, replace);
    if (next === null) {
      this.notify(t('modules.other.visualizer.window.imageTooLarge'));
      return;
    }
    this.gallery = next;
    this.showGallery(replace >= 0 ? replace : next.length - 1);
  }

  private showGallery(index: number): void {
    this.editing = -1;
    this.comparison = [];
    this.pointer = -1;
    this.selected = index;
    this.source = null;
    this.output = this.gallery[index] ?? null;
    this.marking = -1;
    this.dragging = -1;
  }

  private movePage(delta: number): void {
    const to = this.selected + delta;
    if (to < 0 || to >= this.gallery.length) return;
    this.gallery = reorderScan(this.gallery, this.selected, to);
    this.showGallery(to);
  }

  private removePage(): void {
    if (this.selected < 0) return;
    const next = this.gallery.slice();
    next.splice(this.selected, 1);
    this.gallery = next;
    this.showGallery(Math.min(this.selected, next.length - 1));
  }

  private async compare(indices: number[], active: number): Promise<void> {
    if (indices.length !== 2 && indices.length !== 4) return;
    const result = await this.scanRenderer().compareScans(indices.map((index: number) => this.gallery[index]));
    if (!this.attached) return;
    this.selected = -1;
    this.editing = -1;
    this.source = null;
    this.output = result;
    this.comparison = indices;
    this.slot = active;
  }

  private selectThumbnail(index: number): void {
    if (!this.comparison.length) {
      this.showGallery(index);
      return;
    }
    const picks = selectComparisonPage(this.comparison, this.slot, index, this.gallery.length);
    if (picks !== this.comparison) void this.perform(() => this.compare(picks, (this.slot + 1) % picks.length));
  }

  private async saveImage(): Promise<void> {
    if (this.output === null) return;
    const split = this.comparison.length > 0;
    const pages = split ? this.comparison.map((index: number) => this.gallery[index]) : [this.output];
    const name = split ? t('modules.other.visualizer.export.comparisonFile') : t('modules.other.visualizer.export.imageFile');
    const bytes = await this.scanRenderer().scanPng(pages);
    if (!this.attached) return;
    const targets = await new picker.DocumentViewPicker(this.getUIContext().getHostContext() as common.UIAbilityContext)
      .save({ newFileNames: [name] });
    if (!targets.length) return;
    await writeDocumentBytes(targets[0], bytes);
    if (this.attached) this.notify(split ? t('modules.other.visualizer.export.comparisonSaved') :
      t('modules.other.visualizer.export.saved', name));
  }

  private async savePdf(): Promise<void> {
    if (!scanPagesFit(this.gallery)) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
    const bytes = await this.scanRenderer().scanPdf(this.gallery);
    if (!this.attached) return;
    const targets = await new picker.DocumentViewPicker(this.getUIContext().getHostContext() as common.UIAbilityContext).save({
      newFileNames: [t('modules.other.visualizer.export.galleryPdfName') + '.pdf']
    });
    if (!targets.length) return;
    await writeDocumentBytes(targets[0], bytes);
    this.notify(t('modules.other.visualizer.export.pdfExported', this.gallery.length));
  }

  private async insert(asPages: boolean): Promise<void> {
    const pages = asPages ? this.gallery.slice() : this.output === null ? [] : [this.output];
    if (scanPagesFit(pages) && await this.onInsert(pages, asPages)) this.onClose();
  }

  private previewWidth(): number {
    const page = this.output ?? this.source;
    if (page === null) return 1;
    return Math.max(1, Math.min(708, this.viewportWidth * 0.94 - 64,
      Math.max(160, this.viewportHeight * 0.48) * page.width / page.height));
  }

  private previewHeight(): number {
    const page = this.output ?? this.source;
    return page === null ? 1 : this.previewWidth() * page.height / page.width;
  }

  private handleCorner(event: TouchEvent): void {
    if (this.busy || this.source === null || !event.changedTouches.length) return;
    const touch = event.changedTouches[0];
    const width = this.previewWidth();
    const height = this.previewHeight();
    if (event.type === TouchType.Down && this.pointer < 0) {
      this.dragging = this.marking >= 0 ? this.marking : pickCorner(this.corners, touch.x, touch.y, width, height);
      if (this.dragging >= 0) this.pointer = touch.id;
    }
    if (event.type === TouchType.Cancel) {
      this.pointer = -1;
      this.dragging = -1;
      return;
    }
    if (touch.id !== this.pointer || this.dragging < 0) return;
    event.stopPropagation();
    if (event.type === TouchType.Move || event.type === TouchType.Up) {
      this.corners = moveCorner(this.corners, this.dragging, touch.x, touch.y, width, height, this.marking >= 0);
    }
    if (event.type === TouchType.Up) {
      if (this.marking >= 0) this.marking = this.marking === 3 ? -1 : this.marking + 1;
      this.dragging = -1;
      this.pointer = -1;
    }
  }

  @Builder
  Action(label: string, run: () => void, enabled: boolean = true, primary: boolean = false, glyph: number = 0) {
    Row({ space: 5 }) {
      if (glyph !== 0) {
        ToolbarGlyph({ codepoint: glyph, symbol: 'plus', iconSize: 17, color: primary || this.dark ? Color.White : '#17191B' })
      }
      Text(label).fontSize(14).fontWeight(primary ? FontWeight.Medium : FontWeight.Regular)
        .fontColor(primary || this.dark ? Color.White : '#17191B').textAlign(TextAlign.Center)
    }.backgroundColor(primary ? '#0067C0' : (this.dark ? '#22FFFFFF' : '#0B000000'))
      .constraintSize({ minHeight: 40, minWidth: 44 }).padding({ left: 12, right: 12, top: 8, bottom: 8 })
      .borderRadius(7).margin({ right: 6, bottom: 6 })
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(label)
      .opacity(enabled && !this.busy ? 1 : 0.45).enabled(enabled && !this.busy).onClick(() => run())
  }

  @Builder
  Preview() {
    if (this.output !== null) {
      Image('data:image/jpeg;base64,' + this.output.encoded)
        .width(this.previewWidth()).height(this.previewHeight()).objectFit(ImageFit.Contain)
    } else if (this.source !== null) {
      Text(t('modules.other.visualizer.export.cornerHint')).fontSize(13)
        .fontColor(this.dark ? '#CFD3D8' : '#575E64')
      Stack({ alignContent: Alignment.TopStart }) {
        Image('data:image/jpeg;base64,' + this.source.encoded)
          .width('100%').height('100%').objectFit(ImageFit.Fill).hitTestBehavior(HitTestMode.None)
        Polygon().width('100%').height('100%').points([
          [this.corners[0] * this.previewWidth(), this.corners[1] * this.previewHeight()],
          [this.corners[2] * this.previewWidth(), this.corners[3] * this.previewHeight()],
          [this.corners[4] * this.previewWidth(), this.corners[5] * this.previewHeight()],
          [this.corners[6] * this.previewWidth(), this.corners[7] * this.previewHeight()]
        ]).fill('#150067C0').stroke(validSheet(this.corners) ? '#0067C0' : '#C42B1C').strokeWidth(2)
          .hitTestBehavior(HitTestMode.None)
        ForEach([0, 1, 2, 3], (index: number) => {
          Text((index + 1).toString()).fontSize(12).fontColor(Color.White)
            .backgroundColor(index === this.dragging || index === this.marking ? '#D95B00' : '#0067C0')
            .border({ width: 2, color: Color.White }).width(28).height(28).textAlign(TextAlign.Center).borderRadius(14)
            .position({ x: this.corners[2 * index] * this.previewWidth() - 14,
              y: this.corners[2 * index + 1] * this.previewHeight() - 14 }).hitTestBehavior(HitTestMode.None)
        }, (index: number) => index.toString())
      }.width(this.previewWidth()).height(this.previewHeight()).margin({ top: 14, bottom: 14 })
        .onTouch((event: TouchEvent) => this.handleCorner(event))
    }
  }

  @Builder
  EditActions() {
    Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Center }) {
      if (this.source !== null) {
        if (this.output === null) {
          this.Action(this.marking >= 0 ? t('app.scan.markCorner', this.marking + 1) : t('app.scan.remarkCorners'),
            () => { this.marking = 0; })
          this.Action(t('modules.other.visualizer.toolbar.smartCorrection'), () => {
            if (this.source !== null) this.showSource(this.source, this.editing);
          })
          this.Action(t('modules.other.visualizer.toolbar.original'), () => {
            this.corners = fullSheet();
            this.marking = -1;
            this.filter = 0;
            this.turns = 0;
            this.mirror = false;
          })
          this.Action(t('app.scan.correctPreview'),
            () => { void this.perform(() => this.correct(this.turns, this.mirror, this.filter)); },
            this.marking < 0 && validSheet(this.corners), true)
        } else {
          this.Action(t('modules.other.visualizer.toolbar.cancelCorrection'), () => { this.output = null; })
          this.Action(t('modules.other.visualizer.toolbar.rotate'),
            () => { void this.perform(() => this.correct((this.turns + 1) % 4, this.mirror, this.filter)); })
          this.Action(t('modules.other.visualizer.toolbar.mirror'),
            () => { void this.perform(() => this.correct(this.turns, !this.mirror, this.filter)); }, true, this.mirror)
        }
        Select(SCAN_FILTERS.map((key: string): SelectOption => ({ value: t(key) }))).selected(this.filter)
          .enabled(!this.busy).onSelect((index: number) => {
            if (this.output !== null) void this.perform(() => this.correct(this.turns, this.mirror, index));
            else this.filter = index;
          }).margin({ right: 6, bottom: 6 })
      }
      if (this.output !== null) {
        if (this.comparison.length > 0) {
          ForEach(this.comparison, (page: number, slot: number) => {
            this.Action((slot + 1) + ' · ' + t('modules.other.visualizer.window.photoName', page + 1),
              () => { this.slot = slot; }, true, slot === this.slot)
          }, (page: number, slot: number) => slot + ':' + page)
          this.Action(t('modules.other.visualizer.toolbar.singleView'), () => this.showGallery(this.comparison[this.slot]))
        } else if (this.selected < 0) {
          if (this.editing >= 0) {
            this.Action(t('dialogs.common.replace') + ' · ' + t('modules.other.visualizer.window.photoName', this.editing + 1),
              () => this.savePhoto(this.editing), true, true)
          }
          this.Action(t('modules.other.visualizer.layout.gallery'), () => this.savePhoto(-1),
            this.gallery.length < SCAN_PAGE_LIMIT, false, WindowsGlyph.Add)
        } else {
          this.Action(t('modules.other.visualizer.toolbar.smartCorrection'), () => {
            void this.perform(async () => {
              const index = this.selected;
              const bytes = new util.Base64Helper().decodeSync(this.gallery[index].encoded);
              this.showSource(await this.scanRenderer().openScanBytes(bytes), index);
            });
          })
          this.Action(t('controls.pdfOrganizer.moveUp'), () => this.movePage(-1), this.selected > 0)
          this.Action(t('controls.pdfOrganizer.moveDown'), () => this.movePage(1), this.selected + 1 < this.gallery.length)
          this.Action(t('dialogs.common.delete'), () => this.removePage())
        }
        this.Action(this.comparison.length ? t('modules.other.visualizer.toolbar.saveComparison') :
          t('controls.selectionToolbar.saveAsImage'), () => { void this.perform(() => this.saveImage()); })
        this.Action(t('modules.other.visualizer.toolbar.insertBoard'), () => { void this.perform(() => this.insert(false)); },
          true, true)
      }
    }.width('100%')
  }

  @Builder
  Gallery() {
    Text(t('modules.other.visualizer.toolbar.galleryCount', this.gallery.length + '/' + SCAN_PAGE_LIMIT))
      .fontColor(this.dark ? Color.White : Color.Black).fontSize(14).fontWeight(FontWeight.Medium).width('100%')
    Scroll() {
      Row({ space: 8 }) {
        ForEach(this.gallery, (page: ScanPreview, index: number) => {
          Stack({ alignContent: Alignment.BottomStart }) {
            Image('data:image/jpeg;base64,' + page.encoded).width(96).height(76).objectFit(ImageFit.Contain)
              .sourceSize({ width: 192, height: 152 })
            Text((index + 1).toString()).fontSize(12).fontColor(Color.White).backgroundColor('#AA000000').padding(4)
          }.border({ width: this.selected === index || this.comparison.includes(index) ? 2 : 1,
            color: this.selected === index || this.comparison[this.slot] === index ? '#0067C0' :
              (this.comparison.includes(index) ? '#629ABE' : '#55888888') })
            .borderRadius(5).clip(true).enabled(!this.busy).onClick(() => this.selectThumbnail(index))
            .accessibilityText(t('modules.other.visualizer.window.photoName', index + 1))
        }, (page: ScanPreview, index: number) => index + ':' + page.galleryId)
      }
    }.scrollable(ScrollDirection.Horizontal).width('100%').height(84).align(Alignment.Start)
    if (this.comparison.length === 0) { this.GalleryActions() }
  }

  @Builder
  GalleryActions() {
    Flex({ wrap: FlexWrap.Wrap }) {
      if (this.gallery.length >= 2) {
        this.Action(t('modules.other.visualizer.toolbar.splitView', 2), () => {
          void this.perform(() => this.compare(comparisonPages(this.gallery.length, this.selected, 2), 0));
        })
      }
      if (this.gallery.length >= 4) {
        this.Action(t('modules.other.visualizer.toolbar.splitView', 4), () => {
          void this.perform(() => this.compare(comparisonPages(this.gallery.length, this.selected, 4), 0));
        })
      }
      this.Action(t('modules.pdf.toolbar.importByPage'), () => { void this.perform(() => this.insert(true)); })
      this.Action(t('modules.other.visualizer.toolbar.exportGalleryPdf'), () => { void this.perform(() => this.savePdf()); },
        true, true)
      this.Action(t('modules.other.visualizer.toolbar.clearGallery'), () => {
        void this.perform(async () => {
          const choice = await this.getUIContext().getPromptAction().showDialog({
            title: t('modules.other.visualizer.toolbar.clearGallery'),
            buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' },
              { text: t('floatingBar.clear.label'), color: '#C42B1C' }] });
          if (choice.index === 1) {
            this.gallery = [];
            if (this.selected >= 0) this.showGallery(-1);
          }
        });
      })
    }
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      if (this.live) {
        LivePaperPreview({
          viewportWidth: this.viewportWidth, viewportHeight: this.viewportHeight,
          navigation: this.liveNavigation,
          visualizerPackage: this.cameraEntry ? this.visualizerPackage : null,
          allowLiveShare: this.allowLiveShare,
          captureForScan: !this.cameraEntry, inBackground: this.inBackground, allowGallery: this.cameraEntry,
          allowInsert: true, allowShare: true, onStop: () => this.closeLivePreview(),
          onGallery: () => { this.cameraEntry = false; this.live = false; },
          onShare: () => { this.onClose(); this.onShare(); },
          onInsert: async (page: ScanPreview): Promise<boolean> => {
            if (!scanPagesFit([page])) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
            if (!await this.onInsert([page], false)) return false;
            this.onClose();
            return true;
          },
          onCaptured: (bytes: Uint8Array) => {
            this.cameraEntry = false;
            this.live = false;
            void this.perform(async () => { this.showSource(await this.scanRenderer().openScanBytes(bytes)); });
          }
        })
      } else if (this.automatic) {
        // The system camera UI must be full-screen and unobscured.
        DocumentScanner({
          scannerConfig: {
            supportType: [DocType.DOC], maxShotCount: SCAN_PAGE_LIMIT - this.gallery.length,
            defaultFilterId: FilterId.STRENGTHEN, defaultShootingMode: ShootingMode.AUTO,
            saveOptions: [SaveOption.JPG], isGallerySupported: true, isShareable: false
          },
          onResult: (code: number, saveType: SaveOption, uris: string[]) => this.scannerResult(code, saveType, uris)
        }).width('100%').height('100%')
      } else {
        Column({ space: 8 }) {
          Row({ space: 8 }) {
            Row() {
              ToolbarGlyph({ codepoint: WindowsGlyph.Back, symbol: 'chevron_left', iconSize: 23,
                color: this.dark ? Color.White : Color.Black })
            }.width(44).height(44).justifyContent(FlexAlign.Center).enabled(!this.busy)
              .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(t('dialogs.common.back'))
              .onClick(() => this.goBack())
            Text(t('app.scan.title')).fontSize(19).fontWeight(FontWeight.Medium)
              .fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
            if (this.busy) { LoadingProgress().width(24).height(24).color('#0067C0') }
          }.width('100%')
          Scroll() {
            Column({ space: 10 }) {
              if (!this.comparison.length && this.editing < 0) {
                Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Center }) {
                  if (canIUse('SystemCapability.Multimedia.Camera.Core')) {
                    this.Action(t('modules.other.visualizer.layout.startPreview'),
                      () => { this.live = !this.inBackground; }, true, true)
                  }
                  this.Action(t('app.scan.capture'), () => { void this.perform(() => this.choose(true)); })
                  this.Action(t('app.scan.importPhoto'), () => { void this.perform(() => this.choose(false)); })
                  if (this.canAutoScan && this.allowAutomatic) {
                    this.Action(t('modules.infinite.settings.automatic') + ' · ' + t('app.scan.title'),
                      () => { this.automatic = true; }, this.gallery.length < SCAN_PAGE_LIMIT, true)
                  }
                }
              }
              this.Preview()
              if (this.source !== null || this.output !== null) { this.EditActions() }
              if (this.gallery.length > 0 && this.editing < 0) { this.Gallery() }
            }.width('100%')
          }.width('100%').layoutWeight(1).enableScrollInteraction(this.dragging < 0)
        }.padding(16).width('94%')
          .height(this.source === null && this.output === null && !this.gallery.length ?
            Math.min(this.viewportHeight * 0.94, this.viewportWidth < 600 ? 296 : 198) : this.viewportHeight * 0.94)
          .constraintSize({ maxWidth: 780, maxHeight: '94%' })
          .backgroundColor(panelBackground(this.dark, false)).borderRadius(14)
      }
    }.width('100%').height('100%').backgroundColor(this.automatic ? Color.Black : '#77000000')
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).onClick(() => {})
  }
}
