import { t } from '@inkcanvas/core';
import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { SelectionRegionIcon, selectionToolLabel } from './SelectionRegionIcon';
import { ShapeSymbol } from './ShapePicker';
import { themeTokens } from './ThemeTokens';
import { PEN_COLORS_LIGHT, PEN_COLORS_DARK, HIGHLIGHTER_COLORS, packedSwatch } from './PenPaletteCatalog';
import { writingColors, writingSizes } from './TabletLayout';

@Component
export struct TabletWritingBar {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop widthVp: number = 960;
  @Prop board: boolean = false;
  @Prop paperDark: boolean = false;
  @Prop lightPalette: boolean = true;
  @Prop selected: string = 'pen';
  @Prop lassoSelection: boolean = false;
  @Prop showLabels: boolean = false;
  @Prop currentColor: number = 0xFF000000;
  @Prop penSize: number = 5;
  @Prop wash: boolean = false;
  @Prop busy: boolean = false;
  @Prop canUndo: boolean = false;
  @Prop canRedo: boolean = false;
  @Prop focus: boolean = false;
  @Prop pages: boolean = false;
  @Prop viewTools: boolean = false;
  @Prop canClear: boolean = false;
  @Prop fingerPan: boolean = false;
  @Prop shapeKind: number = -1;
  @Prop polygonCount: number = 5;
  @Prop shapeSticky: boolean = false;
  onOptions: (id: string) => void = () => {};
  onCommand: (id: string) => void = () => {};
  onColor: (value: number) => void = () => {};
  onSize: (value: number) => void = () => {};

  private colors(): number[] {
    const marker = this.selected === 'highlighter';
    const swatches = marker ? HIGHLIGHTER_COLORS : this.lightPalette ? PEN_COLORS_LIGHT : PEN_COLORS_DARK;
    const order = marker ? [2, 1, 3, 4, 5, 0] : this.paperDark ? [1, 8, 2, 5, 6, 3, 0] : [0, 8, 2, 6, 4, 3, 7];
    const list = order.slice(0, writingColors(this.widthVp)).map((index: number) => packedSwatch(swatches[index]) >>> 0);
    if ((marker || this.selected === 'pen' || this.selected === 'shapes') && !list.includes(this.currentColor >>> 0)) list[list.length - 1] = this.currentColor >>> 0;
    return list;
  }

  private active(id: string): boolean {
    if (id === 'fingerPan') return this.fingerPan;
    if (id === 'eraser') return this.selected.startsWith('eraser');
    if (id === 'rail') return this.pages && !this.focus;
    if (id === 'focus') return this.focus;
    if (id === 'viewTools') return this.viewTools && !this.focus;
    return this.selected === id;
  }

  private commandEnabled(id: string): boolean {
    if (id === 'clear' || id === 'clearPage') return !this.busy && this.canClear;
    return !this.busy && (id !== 'undo' || this.canUndo) && (id !== 'redo' || this.canRedo);
  }

  @Builder
  private Command(id: string, label: string, glyph: number) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 3 }) {
        Stack({ alignContent: Alignment.TopEnd }) {
          if (id === 'select' && this.active(id) && this.lassoSelection) {
            SelectionRegionIcon({ color: themeTokens(this.dark).accent })
          } else if (id === 'shapes' && this.shapeKind >= 0) {
            ShapeSymbol({ kind: this.shapeKind, sides: this.polygonCount, sticky: this.shapeSticky,
              ink: this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
          } else {
            ToolbarGlyph({ codepoint: glyph, iconSize: 22,
              color: this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary,
              regular: this.regular, useIconFont: this.useIconFont })
          }
          if ((id === 'pen' || id === 'highlighter') && this.active(id)) {
            Row().width(8).height(8).borderRadius(4).offset({ x: 5, y: -2 })
              .border({ radius: 4, width: 0.6, color: themeTokens(this.dark).stroke })
              .backgroundColor('#' + (this.currentColor >>> 0).toString(16).padStart(8, '0'))
          }
        }
        if (this.showLabels) {
          Text(label).fontSize(10).maxLines(1).maxFontScale(1.15).textOverflow({ overflow: TextOverflow.Ellipsis })
            .constraintSize({ maxWidth: 62 }).padding({ left: 2, right: 2 }).textAlign(TextAlign.Center)
            .fontColor(this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
            .accessibilityLevel('no')
        }
      }.justifyContent(FlexAlign.Center)
    }.width(this.showLabels ? 64 : this.widthVp >= 1100 ? 49 : 44).height(46).padding(0).borderRadius(8)
      .backgroundColor(this.active(id) ? themeTokens(this.dark).accentSoft : Color.Transparent)
      .id(id === 'shapes' ? 'ink-shapes' : 'TabletWritingBar-' + id)
      .accessibilityText(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label))
      .accessibilitySelected(this.active(id)).bindTips(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label))
      .enabled(this.commandEnabled(id)).opacity(this.commandEnabled(id) ? 1 : 0.36).hoverEffect(HoverEffect.Highlight)
      .onClick(() => this.onCommand(id))
      .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onOptions(id)))
  }

  @Builder
  private Split() {
    Divider().vertical(true).height(24).color(themeTokens(this.dark).stroke)
      .margin({ left: this.widthVp >= 1000 ? 9 : 4, right: this.widthVp >= 1000 ? 9 : 4 })
  }

  @Builder
  private Colors() {
    ForEach(this.colors(), (packed: number) => {
      Button({ type: ButtonType.Normal }) {
        Stack() {
          Row().width(23).height(23).borderRadius(12).backgroundColor('#' + packed.toString(16))
            .border({ radius: 12, width: 1, color: this.dark ? '#40FFFFFF' : '#22000000' })
          if (packed === (this.currentColor >>> 0) && (this.selected === 'pen' || this.selected === 'highlighter' || this.selected === 'shapes')) {
            Row().width(31).height(31).border({ radius: 16, color: themeTokens(this.dark).accent, width: 1.8 })
          }
        }
      }.width(44).height(46).padding(0).backgroundColor(Color.Transparent).borderRadius(8)
        .accessibilityText('#' + packed.toString(16).slice(2).toUpperCase())
        .accessibilitySelected(packed === (this.currentColor >>> 0)).enabled(!this.busy).hoverEffect(HoverEffect.Highlight)
        .onClick(() => this.onColor(packed))
    }, (packed: number) => packed.toString())
  }

  @Builder
  private Sizes() {
    ForEach(writingSizes(this.selected === 'highlighter', this.wash), (size: number, i: number) => {
      Button({ type: ButtonType.Normal }) {
        Row().width(25).height(1.5 + 2.5 * i).borderRadius(4)
          .backgroundColor(this.penSize === size ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
      }.width(44).height(46).padding(0).borderRadius(8).enabled(!this.busy)
        .backgroundColor(this.penSize === size ? themeTokens(this.dark).accentSoft : Color.Transparent)
        .accessibilityText(t('controls.penPalette.width') + ' ' + size).accessibilitySelected(this.penSize === size)
        .bindTips(t('controls.penPalette.width') + ' ' + size).hoverEffect(HoverEffect.Highlight)
        .onClick(() => this.onSize(size))
    }, (size: number) => size.toString())
  }

  build() {
    Row() {
      if (this.focus) {
        this.Command('navigateBack', t('dialogs.common.back'), WindowsGlyph.Back)
      }
      this.Command('undo', t('board.toolbar.undo'), WindowsGlyph.Undo)
      this.Command('redo', t('board.toolbar.redo'), WindowsGlyph.Redo)
      if (this.widthVp >= 1280) {
        this.Command(this.board ? 'clearPage' : 'clear', this.board ? t('app.board.clearPage') :
          t('floatingBar.clear.label'), WindowsGlyph.Delete)
      }
      this.Split()
      Scroll() {
        Row() {
          this.Command('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand)
          this.Command('select', t('board.toolbar.select'), WindowsGlyph.SelectWpf)
          this.Command('pen', t(this.wash ? 'settings.writing.section.inkWash' : 'board.dock.pen'), WindowsGlyph.PenWpf)
          this.Command('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf)
          this.Command('eraser', t('board.toolbar.eraser'), WindowsGlyph.Eraser)
          this.Command('shapes', t('board.toolbar.shape'), WindowsGlyph.ShapesWpf)
          this.Split()
          Row() {
            this.Colors()
          }.width(44 * writingColors(this.widthVp)).justifyContent(FlexAlign.SpaceEvenly)
          if (this.widthVp >= 960) {
            this.Split()
            this.Sizes()
          }
          if (this.board && this.widthVp >= 1100) {
            this.Split()
            this.Command('insertImage', t('board.toolbar.insertImage'), WindowsGlyph.InsertMedia)
            this.Command('laser', t('app.menu.laser'), WindowsGlyph.Laser)
          } else if (!this.board && this.widthVp >= 1160) {
            this.Split()
            this.Command('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf)
            this.Command('laser', t('app.menu.laser'), WindowsGlyph.Laser)
          }
        }
      }.layoutWeight(1).height(54).align(Alignment.Center).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
      this.Split()
      if (this.widthVp >= 1330) {
        this.Command('fingerPan', t('board.more.oneFingerPan'), WindowsGlyph.Gesture)
      }
      if (this.board) {
        this.Command('paper', t('board.toolbar.canvas'), WindowsGlyph.ColorBackground)
      } else {
        this.Command('viewTools', t('app.courseware.page'), WindowsGlyph.Tools)
      }
      this.Command('rail', t('board.toolbar.pageOverview'), WindowsGlyph.SlideList)
      if (!this.focus) {
        this.Command('focus', t('settings.appearance.toolbar.focus'), WindowsGlyph.FitPage)
      }
      this.Command('more', t('board.toolbar.more'), WindowsGlyph.More)
    }.height(58).width('100%').padding({ left: 8, right: 8 }).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .border({ width: { bottom: 0.7 }, color: themeTokens(this.dark).stroke })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
