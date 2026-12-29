import { t } from '@inkcanvas/core';
import { SelectionRegionIcon, selectionToolLabel, ShapeSymbol, ToolbarGlyph, INK_ICON_REGULAR, WindowsGlyph, themeTokens, HIGHLIGHTER_COLORS,
  PEN_COLORS_LIGHT, PEN_COLORS_DARK, packedSwatch } from '@inkcanvas/controls';

// Tablet reading tools share the board's icon faces and ink settings. The drag
// gesture belongs to the grip so an attempted stroke cannot move the toolbar.
@Component
export struct DocumentTools {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop selected: string = 'mouse';
  @Prop lassoSelection: boolean = false;
  @Prop widthVp: number = 960;
  @Prop currentColor: number = 0xFF000000;
  @Prop lightPalette: boolean = true;
  @Prop canUndo: boolean = false;
  @Prop canRedo: boolean = false;
  @Prop canClear: boolean = false;
  @Prop folded: boolean = false;
  @Prop busy: boolean = false;
  @Prop showLabels: boolean = false;
  @Prop showFinger: boolean = false;
  @Prop fingerPan: boolean = false;
  onCommand: (id: string) => void = () => {};
  @Prop shapeKind: number = -1;
  @Prop polygonCount: number = 5;
  @Prop shapeSticky: boolean = false;
  onOptions: (id: string) => void = () => {};
  onColor: (color: number) => void = () => {};
  onStart: () => void = () => {};
  onMove: (x: number, y: number) => void = () => {};
  onEnd: () => void = () => {};

  private active(id: string): boolean {
    if (id === 'fingerPan') return this.fingerPan;
    return id === this.selected || (id === 'eraser' && this.selected.startsWith('eraser'));
  }

  private swatches(): number[] {
    const marker = this.selected === 'highlighter';
    const palette = marker ? HIGHLIGHTER_COLORS : this.lightPalette ? PEN_COLORS_LIGHT : PEN_COLORS_DARK;
    const colors = (marker ? [2, 1, 3, 4] : [0, 8, 2, 6]).map((i: number) => packedSwatch(palette[i]) >>> 0);
    if ((this.selected === 'pen' || this.selected === 'highlighter' || this.selected === 'shapes') && !colors.includes(this.currentColor >>> 0)) {
      colors[3] = this.currentColor >>> 0;
    }
    return colors;
  }

  private cell(): number {
    return this.showLabels && this.widthVp >= 1100 ? 60 : 48;
  }

  private available(id: string): boolean {
    return !this.busy && (id !== 'undo' || this.canUndo) && (id !== 'redo' || this.canRedo) &&
      (id !== 'clear' || this.canClear);
  }

  @Builder
  private Split() {
    Divider().vertical(true).height(27).width(1).margin({ left: 6, right: 6 }).color(themeTokens(this.dark).stroke)
  }

  @Builder
  private Item(id: string, label: string, glyph: number) {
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
            Row().width(9).height(9).backgroundColor('#' + (this.currentColor >>> 0).toString(16).padStart(8, '0'))
              .border({ radius: 5, width: 1, color: themeTokens(this.dark).stroke }).offset({ x: 6, y: -3 })
          }
        }
        if (this.showLabels && this.widthVp >= 760 && !this.folded) {
          Text(label).fontSize(11).minFontSize(9).maxFontSize(11).maxLines(1).maxFontScale(1.15)
            .constraintSize({ maxWidth: this.cell() - 3 }).textOverflow({ overflow: TextOverflow.Ellipsis })
            .fontColor(this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
        }
      }.justifyContent(FlexAlign.Center)
    }.width(this.cell()).height(this.showLabels && this.widthVp >= 760 && !this.folded ? 54 : 48)
      .padding(1).borderRadius(7).backgroundColor(this.active(id) ? themeTokens(this.dark).accentSoft : Color.Transparent)
      .accessibilityText(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label))
      .bindTips(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label)).hoverEffect(HoverEffect.Highlight)
      .enabled(this.available(id)).opacity(this.available(id) ? 1 : 0.36)
      .id(id === 'shapes' ? 'ink-shapes' : 'DocumentTools-' + id)
      .accessibilitySelected(this.active(id)).onClick(() => this.onCommand(id))
      .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onOptions(id)))
  }

  @Builder
  private Colors() {
    ForEach(this.swatches(), (packed: number) => {
      Button({ type: ButtonType.Normal }) {
        Stack() {
          Row().width(24).height(24).borderRadius(12).backgroundColor('#' + packed.toString(16))
            .border({ radius: 12, width: 1, color: this.dark ? '#58FFFFFF' : '#25000000' })
          if ((this.selected === 'pen' || this.selected === 'highlighter' || this.selected === 'shapes') && packed === (this.currentColor >>> 0)) {
            ToolbarGlyph({ codepoint: WindowsGlyph.CheckMark, iconSize: 15,
              color: (packed & 0xff00) > 0xB000 ? Color.Black : Color.White, regular: this.regular,
              useIconFont: this.useIconFont })
          }
        }
      }.width(46).height(48).padding(0).borderRadius(7).backgroundColor(Color.Transparent)
        .accessibilityText('#' + packed.toString(16).slice(2).toUpperCase())
        .hoverEffect(HoverEffect.Highlight).enabled(!this.busy).onClick(() => this.onColor(packed))
    }, (packed: number) => packed.toString())
  }

  build() {
    Row() {
      Column({ space: 4 }) {
        ForEach([0, 1, 2], (n: number) => {
          Row({ space: 4 }) {
            Row().width(3).height(3).borderRadius(2).backgroundColor(themeTokens(this.dark).textSecondary)
            Row().width(3).height(3).borderRadius(2).backgroundColor(themeTokens(this.dark).textSecondary)
          }
        }, (n: number) => n.toString())
      }.width(30).height(46).justifyContent(FlexAlign.Center)
        .bindTips(t('floatingBar.fold.toggleTooltip')).accessibilityText(t('floatingBar.fold.toggleTooltip'))
        .onClick(() => this.onCommand('toggleCollapse'))
        .gesture(PanGesture().onActionStart(() => this.onStart())
          .onActionUpdate((event: GestureEvent) => this.onMove(event.offsetX, event.offsetY))
          .onActionEnd(() => this.onEnd()).onActionCancel(() => this.onEnd()))
      if (this.folded) {
        this.Item('toggleCollapse', t('floatingBar.fold.expandTooltip'), WindowsGlyph.Tools)
      } else {
        this.Item('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand)
        this.Item('select', t('board.toolbar.select'), WindowsGlyph.SelectWpf)
        this.Split()
        this.Item('pen', t('board.dock.pen'), WindowsGlyph.PenWpf)
        this.Item('highlighter', t('controls.boardPenPalette.highlighter'), WindowsGlyph.HighlightWpf)
        this.Item('eraser', t('board.toolbar.eraser'), WindowsGlyph.Eraser)
        this.Item('shapes', t('board.toolbar.shape'), WindowsGlyph.ShapesWpf)
        if (this.widthVp >= 900) {
          this.Colors()
        }
        this.Split()
        this.Item('undo', t('board.toolbar.undo'), WindowsGlyph.Undo)
        this.Item('redo', t('board.toolbar.redo'), WindowsGlyph.Redo)
        this.Item('clear', t('floatingBar.clear.label'), WindowsGlyph.Delete)
        this.Split()
        if (this.widthVp >= 760) {
          this.Item('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf)
        }
        if (this.showFinger && this.widthVp >= 800) {
          this.Item('fingerPan', t('board.more.oneFingerPan'), WindowsGlyph.Gesture)
        }
        this.Item('tools', t('board.toolbar.more'), WindowsGlyph.More)
      }
    }.padding({ top: 5, bottom: 5, left: 2, right: 6 })
      .backgroundColor(themeTokens(this.dark).surfaceAlt)
      .border({ width: 0.7, radius: 12, color: themeTokens(this.dark).stroke }).borderRadius(12)
      .shadow({ radius: 16, color: '#20000000', offsetY: 4 })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
