import { t } from '@inkcanvas/core';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';
import { MobileSizing } from './MobileSizing';
import { mobileLayout, mobilePages, MobileLayout, phoneNavigation, PhoneNavigation } from './MobileLayout';

class PhoneTool {
  id: string;
  text: string;
  glyph: number;
  enabled: boolean;

  constructor(id: string, text: string, glyph: number, enabled: boolean = true) {
    this.id = id;
    this.text = text;
    this.glyph = glyph;
    this.enabled = enabled;
  }
}

@Component
export struct PhoneWorkspace {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop widthVp: number = 360;
  @Prop heightVp: number = 760;
  @Prop folded: boolean = false;
  @Prop singleCover: boolean = true;
  @Prop wideGutter: boolean = false;
  @State pageInput: string = '';
  @Prop selected: string = 'pen';
  @Prop mode: string = 'board';
  @Prop kind: string = '';
  @Prop busy: boolean = false;
  @Prop sheet: string = '';
  @Prop page: number = 0;
  @Prop count: number = 1;
  @Prop layer: number = 0;
  @Prop layerCount: number = 1;
  @Prop sideBoard: boolean = false;
  @Prop nextAnimation: boolean = false;
  @Prop hasMedia: boolean = false;
  @Prop hasNotes: boolean = false;
  @Prop searchOpen: boolean = false;
  @Prop reading: number = 0;
  @Prop selectedInk: string = '#FF0078D4';
  @Prop hasSelection: boolean = false;
  onCommand: (id: string) => void = () => {};

  private layout(): MobileLayout { return mobileLayout(this.widthVp, this.heightVp, this.mode, this.kind === 'pdf'); }

  private isWord(): boolean { return this.kind === 'docx' || this.kind === 'doc'; }

  private active(id: string): boolean {
    if (id === 'eraser') return this.selected.startsWith('eraser');
    if (id === 'more') return this.sheet === 'more';
    if (id === 'search') return this.searchOpen;
    return this.selected === id;
  }

  private primary(): PhoneTool[] {
    const out: PhoneTool[] = [];
    for (const key of this.layout().tools) {
      if (key === 'pen') out.push(new PhoneTool(key, t('app.toolHint.pen'), WindowsGlyph.PenWpf));
      if (key === 'eraser') out.push(new PhoneTool(key, t('board.toolbar.eraser'), WindowsGlyph.Eraser));
      if (key === 'select') out.push(new PhoneTool(key, t('board.toolbar.select'), WindowsGlyph.SelectWpf));
      if (key === 'undo') out.push(new PhoneTool(key, t('board.toolbar.undo'), WindowsGlyph.Undo));
      if (key === 'redo') out.push(new PhoneTool(key, t('board.toolbar.redo'), WindowsGlyph.Redo));
      if (key === 'shapes') out.push(new PhoneTool(key, t('board.toolbar.shape'), WindowsGlyph.ShapesWpf));
      if (key === 'highlighter') out.push(new PhoneTool(key, t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf));
      if (key === 'more') out.push(new PhoneTool(key, t('board.toolbar.more'), WindowsGlyph.Tools));
      if (key === 'paperScan') out.push(new PhoneTool(key, t('app.menu.paperScan'), WindowsGlyph.Camera));
      if (key === 'search') out.push(new PhoneTool(key, t('modules.pdf.sidebar.tabSearch'), WindowsGlyph.ZoomIn));
      if (key === 'text') out.push(new PhoneTool(key, t('app.courseware.textPreview'), WindowsGlyph.SlideList));
    }
    return out;
  }

  private sections(): PhoneTool[] {
    if (this.sheet === 'documentPages') return [];
    if (this.sheet === 'eraser') {
      return [
        new PhoneTool('eraserCircle', t('controls.eraserPalette.area'), WindowsGlyph.EraserOverlayCircle),
        new PhoneTool('eraserStroke', t('controls.eraserPalette.wholeStroke'), WindowsGlyph.EraserOverlayStroke),
        new PhoneTool('eraserLasso', t('controls.eraserPalette.lasso'), WindowsGlyph.SelectWpf)
      ];
    }
    if (this.sheet === 'pages') {
      return [
        new PhoneTool('pageAdd', t('board.toolbar.addPage'), WindowsGlyph.AddPage, this.count < 99),
        new PhoneTool('pageRemove', t('board.page.deleteTitle'), WindowsGlyph.Delete, this.count > 1),
        new PhoneTool('bgCycle', t('board.dock.cycleBackground'), WindowsGlyph.BoardWpf),
        new PhoneTool('clearPage', t('app.board.clearPage'), WindowsGlyph.Eraser),
        new PhoneTool('boardNavigator', t('board.more.minimap'), WindowsGlyph.ZoomOut),
        new PhoneTool('fitContent', t('app.courseware.fitPage'), WindowsGlyph.FitPage),
        new PhoneTool('clonePage', t('app.board.cloneToNewPage'), WindowsGlyph.InsertMedia, this.count < 99),
        new PhoneTool('boardSide', this.sideBoard ? t('app.menu.backToMainBoard') : t('app.menu.editSideBoard'), WindowsGlyph.BoardWpf)
      ];
    }
    const tools: PhoneTool[] = [];
    const shown = this.layout().tools;
    if (this.hasSelection) tools.push(new PhoneTool('assistantSelection', t('controls.assistant.status.capturing'), WindowsGlyph.Agent));
    if (!shown.includes('pen')) tools.push(new PhoneTool('pen', t('app.toolHint.pen'), WindowsGlyph.PenWpf));
    if (!shown.includes('undo')) tools.push(new PhoneTool('undo', t('board.toolbar.undo'), WindowsGlyph.Undo));
    if (this.mode === 'courseware') {
      if (this.kind === 'pdf') {
        tools.push(new PhoneTool('pdfOrganizer', t('app.menu.pdfOrganizer'), WindowsGlyph.SlideList));
        tools.push(new PhoneTool('saveAnnotatedPdf', t('app.menu.saveAnnotatedPdf'), WindowsGlyph.SaveStrokes));
        tools.push(new PhoneTool('search', t('modules.pdf.sidebar.tabSearch'), WindowsGlyph.ZoomIn));
        tools.push(new PhoneTool('reading', this.reading === 0 ? t('app.courseware.pdfMode.singleContinuous') :
          this.reading === 1 ? t('app.courseware.pdfMode.spreadContinuous') : t('app.courseware.pdfMode.single'), WindowsGlyph.Pdf));
        if (this.reading === 2) {
          tools.push(new PhoneTool('cover', this.singleCover ? t('app.courseware.spreadCover') : t('app.courseware.singleCover'), WindowsGlyph.BoardWpf));
          tools.push(new PhoneTool('gutter', this.wideGutter ? t('app.courseware.narrowGutter') : t('app.courseware.wideGutter'), WindowsGlyph.LRSwitch));
        }
      } else {
        tools.push(new PhoneTool('saveAnnotatedPdf', t('app.menu.saveAnnotatedPdf'), WindowsGlyph.SaveStrokes));
        tools.push(new PhoneTool('pdfOrganizer', t('modules.pdf.toolbar.importToBoard'), WindowsGlyph.BoardWpf));
        tools.push(new PhoneTool('text', t('app.courseware.textPreview'), WindowsGlyph.SlideList));
        if (this.isWord()) {
          tools.push(new PhoneTool('slides', t('board.pageNavigator.overview'), WindowsGlyph.SlideList));
          tools.push(new PhoneTool('editWord', t('app.courseware.editBody'), WindowsGlyph.PenWpf));
          tools.push(new PhoneTool('saveWord', t('app.courseware.saveAsDocx'), WindowsGlyph.SaveStrokes));
          tools.push(new PhoneTool('wordOriginal', t('app.courseware.systemPreview'), WindowsGlyph.OpenStrokes));
        } else {
          tools.push(new PhoneTool('slides', t('app.office.slidePanel.title'), WindowsGlyph.SlideList));
          if (this.hasNotes) tools.push(new PhoneTool('notes', t('app.courseware.notes'), WindowsGlyph.GuideWpf));
          if (this.hasMedia) tools.push(new PhoneTool('media', t('app.courseware.embeddedMedia'), WindowsGlyph.Video));
        }
        tools.push(new PhoneTool('fullscreen', t('board.more.fullscreen'), WindowsGlyph.FitPage));
        tools.push(new PhoneTool('fitPage', t('app.courseware.fitPage'), WindowsGlyph.FitPage));
      }
      tools.push(new PhoneTool('explain', t('app.courseware.assistant'), WindowsGlyph.Agent));
      tools.push(new PhoneTool('pptExit', t('dialogs.common.close'), WindowsGlyph.Close));
    } else {
      tools.push(new PhoneTool('courseware', t('app.menu.openCourseware'), WindowsGlyph.Pdf));
      tools.push(new PhoneTool('paperScan', t('app.menu.paperScan'), WindowsGlyph.Camera));
      if (this.mode === 'board') {
        tools.push(new PhoneTool('boardFormula', t('board.aiCard.latexLabel'), 0));
        tools.push(new PhoneTool('insertImage', t('board.more.insertImage'), WindowsGlyph.InsertMedia));
        tools.push(new PhoneTool('insertVideo', t('board.file.insertVideo'), WindowsGlyph.Video));
        tools.push(new PhoneTool('openBoard', t('board.file.openBoard'), WindowsGlyph.OpenStrokes));
        tools.push(new PhoneTool('saveBoard', t('app.menu.saveBoard'), WindowsGlyph.SaveStrokes));
        tools.push(new PhoneTool('pages', t('board.more.pageManagement'), WindowsGlyph.SlideList));
        tools.push(new PhoneTool('geometryConstruction', t('app.construction.title'), WindowsGlyph.ShapesWpf));
        tools.push(new PhoneTool('inkCast', t('app.inkCast.title'), WindowsGlyph.LRSwitch));
      } else {
        tools.push(new PhoneTool('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf));
      }
    }
    tools.push(new PhoneTool('shareCanvas', t('app.mobile.shareImage'), WindowsGlyph.Share));
    tools.push(new PhoneTool('aiLibrary', t('app.menu.aiLibrary'), WindowsGlyph.Agent));
    tools.push(new PhoneTool('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf));
    tools.push(new PhoneTool('shapes', t('board.toolbar.shape'), WindowsGlyph.ShapesWpf));
    tools.push(new PhoneTool('select', t('board.toolbar.select'), WindowsGlyph.SelectWpf));
    tools.push(new PhoneTool('mouse', t('board.more.oneFingerPan'), WindowsGlyph.Hand));
    tools.push(new PhoneTool('eraserOptions', t('board.toolbar.eraser'), WindowsGlyph.Eraser));
    tools.push(new PhoneTool('redo', t('board.toolbar.redo'), WindowsGlyph.Redo));
    tools.push(new PhoneTool('tools', t('app.desktopToolbar.moreTools'), WindowsGlyph.Tools));
    tools.push(new PhoneTool('settings', t('board.more.settings'), WindowsGlyph.Settings));
    tools.push(new PhoneTool('toggleCollapse', t('board.toolbar.collapse'), WindowsGlyph.FoldWpf));
    if (this.mode === 'board') tools.push(new PhoneTool('exit', t('board.dock.exitBoard'), WindowsGlyph.ExitBoard));
    if (this.mode === 'annotate') tools.push(new PhoneTool('clear', t('floatingBar.clear.label'), WindowsGlyph.Delete));
    return tools;
  }

  @Builder
  private Glyph(code: number, text: string, active: boolean = false) {
    IconGlyph({
      symbol: '', fallback: text.substring(0, 1), size: this.useIconFont ? 22 : 14,
      color: active ? (this.dark ? '#FF8BC8FF' : '#FF005CA9') : themeTokens(this.dark).textPrimary,
      enabled: false, fluentCodepoint: code, regular: this.regular, useIconFont: this.useIconFont
    })
  }

  @Builder
  private ButtonItem(id: string, label: string, icon: number, enabled: boolean = true) {
    Column({ space: 2 }) {
      this.Glyph(icon, label, this.active(id))
      if (this.active(id) && (id === 'pen' || id === 'highlighter')) {
        Row().width(18).height(4).backgroundColor(this.selectedInk).borderRadius(2)
          .border({ width: 0.5, color: this.dark ? '#66FFFFFF' : '#44000000' })
      }
    }
    .width(this.layout().button).height(this.layout().button).justifyContent(FlexAlign.Center)
    .backgroundColor(this.active(id) ? (this.dark ? '#FF273E57' : '#FFE4F1FD') : Color.Transparent).borderRadius(12)
    .accessibilityText(label).bindTips(label)
    .enabled(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.38)
    .onClick(() => this.onCommand(id))
  }

  @Builder
  private Rail() {
    if (this.folded) {
      Column() {
        this.ButtonItem('toggleCollapse', t('controls.selectionToolbar.expand'), WindowsGlyph.PenWpf)
      }.padding(5).backgroundColor(themeTokens(this.dark).surface).borderRadius(20).shadow(ShadowStyle.OUTER_DEFAULT_SM)
    } else if (this.layout().side) {
      Column() {
        ForEach(this.primary(), (item: PhoneTool) => {
          this.ButtonItem(item.id, item.text, item.glyph)
        }, (item: PhoneTool) => item.id + item.text)
      }.padding(MobileSizing.RAIL_PADDING).backgroundColor(themeTokens(this.dark).surface)
        .borderRadius(18).shadow(ShadowStyle.OUTER_DEFAULT_SM)
    } else {
      Row() {
        ForEach(this.primary(), (item: PhoneTool) => {
          this.ButtonItem(item.id, item.text, item.glyph)
        }, (item: PhoneTool) => item.id + item.text)
      }.padding(MobileSizing.RAIL_PADDING).backgroundColor(themeTokens(this.dark).surface)
        .borderRadius(18).shadow(ShadowStyle.OUTER_DEFAULT_SM)
    }
  }

  private navigationLayout(): PhoneNavigation {
    return phoneNavigation(this.widthVp, this.heightVp, this.mode);
  }

  @Builder
  private Navigation() {
    Row({ space: 1 }) {
      if (this.mode === 'board' || this.mode === 'courseware') {
        if (this.navigationLayout().previous) {
          this.ButtonItem('pagePrev', t('board.toolbar.previousPage'), WindowsGlyph.PageLeft, this.page > 0)
        }
        Text((this.page + 1) + ' / ' + this.count)
          .fontColor(themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center)
          .fontSize(14).fontWeight(FontWeight.Medium).height(48).width(this.navigationLayout().counter)
          .maxLines(1).minFontSize(10).maxFontSize(14).focusable(true)
          .accessibilityText(t('board.toolbar.pageOverview') + ' ' + (this.page + 1) + ' / ' + this.count)
          .onClick(() => { if (!this.busy) this.onCommand('pages'); })
        if (this.navigationLayout().next) {
          this.ButtonItem('pageNext', this.nextAnimation ? t('app.courseware.nextAnimation') : t('board.toolbar.nextPage'),
            this.nextAnimation ? WindowsGlyph.ReplayWpf : WindowsGlyph.PageRight, this.page + 1 < this.count || this.nextAnimation)
        }
        if (this.navigationLayout().endAction) {
          if (this.mode === 'board') {
            this.ButtonItem('pageAdd', t('board.toolbar.addPage'), WindowsGlyph.AddPage, this.count < 99)
          } else {
            this.ButtonItem('pptExit', t('dialogs.common.close'), WindowsGlyph.Close)
          }
        }
      } else {
        this.ButtonItem('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf)
        if (this.navigationLayout().next) {
          this.ButtonItem('courseware', t('app.menu.openCourseware'), WindowsGlyph.Pdf)
        }
        if (this.navigationLayout().previous) {
          this.ButtonItem('settings', t('board.more.settings'), WindowsGlyph.Settings)
        }
      }
      if (this.navigationLayout().open) {
        this.ButtonItem('courseware', t('app.menu.openCourseware'), WindowsGlyph.Pdf)
      }
      if (this.navigationLayout().share) {
        this.ButtonItem('shareCanvas', t('app.mobile.shareImage'), WindowsGlyph.Share)
      }
    }.padding({ left: 5, right: 5, top: 2, bottom: 2 }).backgroundColor(themeTokens(this.dark).surface)
      .borderRadius(18).shadow(ShadowStyle.OUTER_DEFAULT_SM)
  }

  @Builder
  private Pages() {
    Flex({ wrap: FlexWrap.Wrap }) {
      ForEach(mobilePages(this.count), (index: number) => {
        Text((index + 1).toString()).width(48).height(48).textAlign(TextAlign.Center)
          .fontWeight(index === this.page ? FontWeight.Bold : FontWeight.Normal)
          .backgroundColor(index === this.page ? '#FF0067C0' : themeTokens(this.dark).surfaceAlt)
          .fontColor(index === this.page ? Color.White : themeTokens(this.dark).textPrimary)
          .margin({ right: 5, bottom: 5 }).borderRadius(10)
          .accessibilityText(t('board.toolbar.page') + ' ' + (index + 1))
          .onClick(() => this.onCommand('jump:' + index))
      }, (index: number) => index.toString())
    }.width('100%')
    Row() {
      this.ButtonItem('layerPrev', t('app.board.layerLabel', this.layer + 1, this.layerCount), WindowsGlyph.PageLeft, this.layer > 0)
      Text(t('app.board.layerLabel', this.layer + 1, this.layerCount)).layoutWeight(1)
        .fontColor(themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center).fontSize(14)
      this.ButtonItem('layerNext', t('app.board.layerLabel', this.layer + 1, this.layerCount), WindowsGlyph.PageRight,
        this.layer + 1 < this.layerCount)
      this.ButtonItem('layerAdd', t('app.board.newLayer'), WindowsGlyph.AddPage, this.layerCount < 64)
    }.width('100%').margin({ top: 6, bottom: 10 })
  }

  @Builder
  private Menu() {
    Column() {
      Row({ space: 6 }) {
        Text(this.sheet === 'documentPages' ? t('app.courseware.page') : this.sheet === 'pages' ? t('board.more.pageManagement') : this.sheet === 'eraser' ?
          t('board.toolbar.eraser') : t('board.more.quickTools')).layoutWeight(1).fontSize(18)
          .fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary).maxLines(2)
        this.ButtonItem('dismiss', t('dialogs.common.close'), WindowsGlyph.Close)
      }.width('100%').padding({ left: 8 })
      Scroll() {
        Column() {
          if (this.sheet === 'pages') {
            this.Pages()
          } else if (this.sheet === 'documentPages') {
            Row({ space: 8 }) {
              TextInput({ text: this.pageInput, placeholder: '1 – ' + this.count }).type(InputType.Number)
                .layoutWeight(1).height(48).accessibilityText(t('app.courseware.page'))
                .onChange((text: string) => { this.pageInput = text; })
              Button(t('board.common.confirm')).height(48)
                .enabled(Number.isInteger(Number(this.pageInput)) && Number(this.pageInput) > 0 && Number(this.pageInput) <= this.count)
                .onClick(() => { this.onCommand('jump:' + (Number(this.pageInput) - 1)); this.pageInput = ''; })
            }.width('100%')
          }
          Flex({ wrap: FlexWrap.Wrap }) {
            ForEach(this.sections(), (item: PhoneTool) => {
              Row({ space: 6 }) {
                if (item.id === 'boardFormula') {
                  Text('∑').fontSize(22).fontColor(themeTokens(this.dark).textPrimary)
                } else {
                  this.Glyph(item.glyph, item.text, this.active(item.id))
                }
                Text(item.text).fontSize(14).maxLines(3).textOverflow({ overflow: TextOverflow.Ellipsis })
                  .fontColor(item.id === 'pageRemove' || item.id === 'clearPage' ?
                    (this.dark ? '#FFFFB4AB' : '#FFB42318') : themeTokens(this.dark).textPrimary).layoutWeight(1)
              }
              .width(this.layout().columns === 3 ? '32%' : this.layout().columns === 2 ? '49%' : '99%')
              .constraintSize({ minHeight: 58 })
              .padding({ left: 10, right: 8, top: 8, bottom: 8 })
              .margin({ right: '1%', bottom: 6 }).borderRadius(12)
              .backgroundColor(this.active(item.id) ? (this.dark ? '#FF273E57' : '#FFE4F1FD') : themeTokens(this.dark).surfaceAlt)
              .enabled(item.enabled && !this.busy).opacity(item.enabled && !this.busy ? 1 : 0.38)
              .accessibilityText(item.text).onClick(() => this.onCommand(item.id))
            }, (item: PhoneTool) => item.id + item.text + ':' + item.enabled)
          }.width('100%')
        }.width('100%')
      }.width('100%').layoutWeight(1).scrollBar(BarState.Auto)
    }.padding({ left: 12, right: 8, bottom: 12, top: 4 }).width('100%')
      .height(Math.min(this.heightVp - 12, this.sheet === 'documentPages' ? 150 : this.sheet === 'eraser' ? 204 : Math.max(330, this.heightVp * 0.72)))
      .constraintSize({ maxWidth: 690, maxHeight: 610 }).borderRadius({ topLeft: 22, topRight: 22 })
      .backgroundColor(themeTokens(this.dark).surface).onClick(() => {})
  }

  build() {
    Stack({ alignContent: this.layout().side ? Alignment.End : Alignment.Bottom }) {
      if (this.sheet.length > 0) {
        Stack({ alignContent: Alignment.Bottom }) {
          Row().width('100%').height('100%').backgroundColor('#50000000').onClick(() => this.onCommand('dismiss'))
          this.Menu()
        }.width('100%').height('100%')
      } else {
        if (!this.folded && !this.searchOpen) {
          Stack({ alignContent: Alignment.Top }) {
            this.Navigation()
          }.width('100%').height('100%').padding({ top: this.layout().margin,
            right: this.layout().side ? 68 : 0 }).hitTestBehavior(HitTestMode.Transparent)
        }
        this.Rail()
      }
    }.width('100%').height('100%')
      .padding({ right: !this.sheet && this.layout().side ? this.layout().margin : 0,
        bottom: !this.sheet && !this.layout().side ? this.layout().margin : 0 })
      .hitTestBehavior(this.sheet ? HitTestMode.Default : HitTestMode.Transparent)
  }
}
