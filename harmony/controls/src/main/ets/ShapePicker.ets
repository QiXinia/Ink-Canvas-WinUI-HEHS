// @parity src/InkCanvas.Controls/Controls/ShapePreview.cs
import { ShapeKind, t } from '@inkcanvas/core';
import { QUICK_SHAPES, SHAPE_TAB_KEYS, SHAPE_TAB_ICONS, shapeTab, shapeGridRows, polygonGridRows, ShapePickerLayout, ShapeMenuEntry } from './ShapePickerCatalog';
import { shapePreview } from './ShapePreview';
import { themeTokens } from './ThemeTokens';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { packedSwatch, PEN_COLORS_DARK, PEN_COLORS_LIGHT, PEN_WIDTH_MIN, PEN_WIDTH_MAX, PEN_WIDTH_STEP } from './PenPaletteCatalog';

@Component
export struct ShapeSymbol {
  @Prop @Watch('draw') kind: number = 0;
  @Prop @Watch('draw') sides: number = 5;
  @Prop @Watch('draw') ink: string = '#202831';
  @Prop @Watch('draw') iconWidth: number = 28;
  @Prop @Watch('draw') iconHeight: number = 24;
  @Prop sticky: boolean = false;
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));

  private draw(): void {
    const ctx = this.context;
    const paths = shapePreview(this.kind, this.iconWidth, this.iconHeight, this.sides);
    ctx.clearRect(0, 0, this.iconWidth, this.iconHeight);
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.lineWidth = 1.45;
    const ink = this.ink;
    ctx.strokeStyle = ink;
    ctx.fillStyle = ink;
    for (const path of paths) {
      ctx.beginPath();
      if (path.length === 1) {
        ctx.arc(path[0].X, path[0].Y, 1.4, 0, 2 * Math.PI);
        ctx.fill();
      } else {
        ctx.moveTo(path[0].X, path[0].Y);
        for (let i = 1; i < path.length; i++) ctx.lineTo(path[i].X, path[i].Y);
        ctx.stroke();
      }
    }
  }

  build() {
    Stack({ alignContent: Alignment.BottomEnd }) {
      Canvas(this.context).width(this.iconWidth).height(this.iconHeight).onReady(() => this.draw())
      if (this.sticky) {
        Text('∞').fontSize(15).fontWeight(FontWeight.Bold).fontColor(this.ink)
          .height(14).offset({ x: 6, y: 7 })
      }
    }.hitTestBehavior(HitTestMode.None)
  }
}

@Component
export struct ShapePreviewCell {
  @Prop kind: number = 0;
  @Prop label: string = '';
  @Prop sides: number = 5;
  @Prop named: boolean = false;
  @Prop quick: boolean = false;
  @Prop selected: boolean = false;
  @Prop dark: boolean = true;
  @Prop cellSize: number = 58;
  onSelect: (kind: number, longPress: boolean) => void = () => {};

  build() {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 5 }) {
        ShapeSymbol({ kind: this.kind, sides: this.sides, iconWidth: this.named ? 46 : 35,
          iconHeight: this.named && this.cellSize < 102 ? 26 : this.named ? 31 : 27,
          ink: this.selected ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
        if (this.named) {
          Text(this.label).fontSize(13).maxFontSize(13).minFontSize(10).maxLines(this.cellSize < 102 ? 4 : 3).maxFontScale(1.3)
            .textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center).height(this.cellSize < 102 ? 48 : 38)
            .fontColor(this.selected ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
            .width('100%').padding({ left: 4, right: 4 })
        }
      }.width('100%').justifyContent(FlexAlign.Center)
    }.width(this.cellSize).height(this.named ? 86 : 44).padding(0).borderRadius(9)
      .backgroundColor(this.selected ? themeTokens(this.dark).accentSoft :
        this.named ? themeTokens(this.dark).surfaceAlt : this.quick ? themeTokens(this.dark).surface : Color.Transparent)
      .border({ width: 1, color: this.selected ? themeTokens(this.dark).accent : Color.Transparent, radius: 9 })
      .accessibilityText(this.label).accessibilitySelected(this.selected).hoverEffect(HoverEffect.Highlight)
      .onClick(() => this.onSelect(this.kind, false))
      .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onSelect(this.kind, true)))
  }
}

@Component
export struct ShapePicker {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = true;
  @Prop selectedKind: number = -1;
  @State tab: number = 0;
  @State quickTab: number = -1;
  @Prop initialContinuous: boolean = false;
  @State continuous: boolean = false;
  @Prop sides: number = 5;
  @Prop library: boolean = false;
  @Prop aboveToolbar: boolean = true;
  @Prop polygons: boolean = false;
  @Prop paperDark: boolean = false;
  @Prop initialColor: number = 0xFF000000;
  @Prop initialWidth: number = 5;
  @State color: number = 0xFF000000;
  @State penWidth: number = 5;
  @Prop uiScale: number = 1;
  @Prop availableWidth: number = 360;
  @Prop availableHeight: number = 600;
  onContinuous: (active: boolean) => void = () => {};
  onLibrary: (polygons: boolean) => void = () => {};
  onBack: () => void = () => {};
  onClose: () => void = () => {};
  onSelect: (kind: number, hold: boolean, sides: number, color: number, width: number) => void = () => {};
  private scroller: Scroller = new Scroller();

  aboutToAppear(): void {
    this.tab = shapeTab(this.selectedKind);
    this.quickTab = this.selectedKind < 0 || QUICK_SHAPES.includes(this.selectedKind) ? -1 : this.tab;
    this.color = this.initialColor >>> 0;
    this.penWidth = this.initialWidth;
    this.continuous = this.initialContinuous;
  }

  private toggleContinuous(): void {
    this.continuous = !this.continuous;
    this.onContinuous(this.continuous);
  }

  private layout(): ShapePickerLayout {
    return new ShapePickerLayout(this.availableWidth, this.availableHeight, this.uiScale, this.library, this.polygons, this.quickTab < 0);
  }

  private anchorShift(): number {
    const limit = Math.max(0, (this.availableWidth - this.layout().width) / 2 - 10);
    if (limit < 1) return 0;
    try {
      const ui = this.getUIContext();
      const icon = ui.getComponentUtils().getRectangleById('ink-shapes');
      if (icon.size.width <= 0) return 0;
      const x = ui.px2vp(icon.windowOffset.x + icon.size.width / 2);
      return Math.max(-limit, Math.min(limit, x - this.availableWidth / 2));
    } catch (_) {
      return 0;
    }
  }

  private colors(): number[] {
    const swatches = this.dark ? PEN_COLORS_DARK : PEN_COLORS_LIGHT;
    const order = [this.paperDark ? 1 : 0, 8, 2, 6, 4, 3, this.paperDark ? 0 : 1];
    const inks = order.slice(0, this.layout().swatchCount).map((i: number) => packedSwatch(swatches[i]) >>> 0);
    const original = this.initialColor >>> 0;
    if (!inks.includes(original)) inks[inks.length - 1] = original;
    return inks;
  }

  private choose(kind: number, hold: boolean, count: number): void {
    if (kind === ShapeKind.Polygon && !this.polygons && !hold) {
      this.onLibrary(true);
      this.scroller.scrollEdge(Edge.Top);
      return;
    }
    this.onSelect(kind, hold || this.continuous, count, this.color, this.penWidth);
  }

  private showCategory(index: number): void {
    if (!this.library) this.quickTab = this.quickTab === index ? -1 : index;
    this.tab = index;
    this.scroller.scrollEdge(Edge.Top);
  }

  @Builder
  private WidthSlider() {
    Row({ space: 4 }) {
      Slider({ value: this.penWidth, min: PEN_WIDTH_MIN, max: PEN_WIDTH_MAX, step: PEN_WIDTH_STEP })
        .layoutWeight(1).height(44).trackThickness(4).blockSize({ width: 16, height: 16 })
        .selectedColor(themeTokens(this.dark).accent).blockColor(themeTokens(this.dark).accent)
        .trackColor(this.dark ? '#40FFFFFF' : '#28000000').accessibilityText(t('controls.penPalette.width'))
        .onChange((width: number) => { this.penWidth = Math.round(width); })
      Text(this.penWidth.toString()).fontSize(14).maxLines(1).maxFontScale(1.3).width(27)
        .fontColor(themeTokens(this.dark).textSecondary).textAlign(TextAlign.Center)
    }.width(this.layout().widthSlider).height(44)
  }

  @Builder
  private StyleChoices() {
    Scroll() {
      Row() {
        ForEach(this.colors(), (ink: number) => {
          Button({ type: ButtonType.Normal }) {
            Stack() {
              Row().width(22).height(22).borderRadius(11).backgroundColor('#' + ink.toString(16).padStart(8, '0'))
                .border({ width: 0.7, radius: 11, color: themeTokens(this.dark).stroke })
              if (this.color === ink) {
                Row().width(29).height(29).border({ width: 1.7, radius: 15, color: themeTokens(this.dark).accent })
              }
            }
          }.width(44).height(46).padding(0).borderRadius(8).backgroundColor(Color.Transparent)
            .accessibilityText('#' + ink.toString(16).padStart(8, '0').slice(2).toUpperCase()).accessibilitySelected(this.color === ink)
            .hoverEffect(HoverEffect.Highlight).onClick(() => { this.color = ink; })
        }, (ink: number) => ink.toString())
        Divider().vertical(true).height(19).width(1).color(themeTokens(this.dark).stroke).margin({ left: 5, right: 5 })
        ForEach([2, 5, 10], (width: number, i: number) => {
          Button({ type: ButtonType.Normal }) {
            Row().width(24).height(1.5 + i * 2.25).borderRadius(4)
              .backgroundColor(this.penWidth === width ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          }.width(44).height(44).padding(0).borderRadius(8)
            .backgroundColor(this.penWidth === width ? themeTokens(this.dark).accentSoft : Color.Transparent)
            .accessibilityText(t('controls.penPalette.width') + ' ' + width).accessibilitySelected(this.penWidth === width)
            .hoverEffect(HoverEffect.Highlight).onClick(() => { this.penWidth = width; })
        }, (width: number) => width.toString())
      }.height(48)
    }.layoutWeight(1).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
  }

  @Builder
  private StyleRow() {
    Row() {
      this.StyleChoices()
      if (this.layout().widthSlider > 0 && !this.layout().extraWidthRow) {
        this.WidthSlider()
      }
    }.width('100%').height(48).padding({ right: this.layout().extraWidthRow ? 0 : 4 })
    if (this.layout().extraWidthRow) {
      this.WidthSlider()
    }
  }

  @Builder
  private Action(code: number, label: string, fallback: string, action: () => void, active: boolean = false) {
    Button({ type: ButtonType.Normal }) {
      IconGlyph({ symbol: '', fallback: fallback, size: 20, enabled: false, fluentCodepoint: code,
        color: active ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary,
        regular: this.regular, useIconFont: this.useIconFont })
    }.width(44).height(44).padding(0).borderRadius(8)
      .backgroundColor(active ? themeTokens(this.dark).accentSoft : Color.Transparent)
      .accessibilityText(label).accessibilitySelected(active).bindTips(label).hoverEffect(HoverEffect.Highlight)
      .onClick(() => action())
  }

  @Builder
  private Pin() {
    this.Action(WindowsGlyph.Pin, t('controls.a11y.continuousDraw'), '∞',
      () => this.toggleContinuous(), this.continuous)
  }

  @Builder
  private CompactBar() {
    Row() {
      Scroll() {
        Row() {
          ForEach(SHAPE_TAB_KEYS, (key: string, index: number) => {
            Button({ type: ButtonType.Normal }) {
              ShapeSymbol({ kind: SHAPE_TAB_ICONS[index], iconWidth: 23, iconHeight: 23,
                ink: this.quickTab === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary })
            }.height(44).width(Math.max(40, (this.layout().width - 110) / 5)).padding(0).borderRadius(8)
              .backgroundColor(this.quickTab === index ? themeTokens(this.dark).accentSoft : Color.Transparent)
              .hoverEffect(HoverEffect.Highlight).accessibilityText(t(key)).accessibilitySelected(this.quickTab === index)
              .onClick(() => this.showCategory(index))
          }, (key: string) => key)
        }.height(44)
      }.layoutWeight(1).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
      Divider().vertical(true).color(themeTokens(this.dark).stroke).height(20).margin({ left: 4, right: 4 })
      this.Pin()
      this.Action(WindowsGlyph.Library, t('controls.shapeMenu.chooseLibrary'), '▦', () => this.onLibrary(false))
    }.width('100%').height(52).padding({ left: 5, right: 5 })
  }

  @Builder
  private LibraryHeader() {
    Row({ space: 3 }) {
      this.Action(WindowsGlyph.Back, t('dialogs.common.back'), '←', () => this.onBack())
      Text(this.polygons ? t('controls.shapeMenu.polygons') : t('controls.shapeMenu.library').replace('▾', '').trim())
        .fontSize(17).fontWeight(FontWeight.Medium).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
      if (this.layout().width >= 452) {
        Button({ type: ButtonType.Normal }) {
          Row({ space: 6 }) {
            IconGlyph({ symbol: '', fallback: '∞', size: 17, enabled: false, fluentCodepoint: WindowsGlyph.Pin,
              color: this.continuous ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary,
              regular: this.regular, useIconFont: this.useIconFont })
            Text(t('controls.a11y.continuousDraw')).fontSize(13).maxLines(1)
              .fontColor(this.continuous ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary)
          }
        }.height(44).padding({ left: 12, right: 12 }).borderRadius(9).hoverEffect(HoverEffect.Highlight)
          .backgroundColor(this.continuous ? themeTokens(this.dark).accentSoft : Color.Transparent)
          .accessibilitySelected(this.continuous).onClick(() => this.toggleContinuous())
      } else {
        this.Pin()
      }
      this.Action(WindowsGlyph.Close, t('controls.popupHeader.close'), '×', () => this.onClose())
    }.width('100%').height(54).padding({ left: 6, right: 6 })
    if (!this.polygons) {
      Row({ space: 2 }) {
        ForEach(SHAPE_TAB_KEYS, (key: string, index: number) => {
          Button({ type: ButtonType.Normal }) {
            Text(index === 4 && this.layout().width < 490 && t(key).length > 6 ? t('board.toolbar.more') : t(key))
              .fontSize(this.layout().width < 390 ? 12 : 14).minFontSize(10)
              .maxFontSize(this.layout().width < 390 ? 12 : 14).maxLines(index === 0 ? 2 : 1)
              .textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center)
              .fontColor(this.tab === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary)
              .fontWeight(this.tab === index ? FontWeight.Medium : FontWeight.Regular)
          }.height(44).padding(2).layoutWeight(index === 0 ? 1.7 : 1).borderRadius(8)
            .backgroundColor(this.tab === index ? themeTokens(this.dark).accentSoft : Color.Transparent)
            .hoverEffect(HoverEffect.Highlight).accessibilityText(t(key)).accessibilitySelected(this.tab === index)
            .onClick(() => this.showCategory(index))
        }, (key: string) => key)
      }.width('100%').padding({ left: 10, right: 10, bottom: 6 })
    }
    Divider().color(themeTokens(this.dark).stroke)
  }

  @Builder
  private ShapeGrid() {
    Scroll(this.scroller) {
      Column({ space: this.library ? 6 : 2 }) {
        if (this.polygons) {
          ForEach(polygonGridRows(this.layout().columns), (row: number[]) => {
            Row({ space: 6 }) {
              ForEach(row, (n: number) => {
                ShapePreviewCell({ kind: ShapeKind.Polygon, sides: n, named: true,
                  label: t('controls.shapeMenu.verticesFormat', n), dark: this.dark,
                  selected: this.sides === n, cellSize: this.layout().itemWidth,
                  onSelect: (kind: number, hold: boolean) => this.choose(kind, hold, n)
                })
              }, (n: number) => n.toString())
            }.width('100%')
          }, (row: number[]) => row.join('-'))
        } else {
          ForEach(shapeGridRows(this.library ? this.tab : this.quickTab, this.layout().columns), (row: ShapeMenuEntry[]) => {
            Row({ space: this.library ? 6 : 2 }) {
              ForEach(row, (entry: ShapeMenuEntry) => {
                ShapePreviewCell({
                  kind: entry.Kind, sides: this.sides, label: t(entry.LabelKey), selected: this.selectedKind === entry.Kind,
                  dark: this.dark, named: this.library, quick: !this.library && this.quickTab < 0, cellSize: this.layout().itemWidth,
                  onSelect: (kind: number, hold: boolean) => this.choose(kind, hold, this.sides)
                })
              }, (entry: ShapeMenuEntry) => entry.Id)
            }.width('100%')
          }, (row: ShapeMenuEntry[]) => row[0].Id + '-' + row.length)
        }
        if (this.library && !this.layout().inlineStyles) {
          this.StyleRow()
        }
      }.width('100%').padding(this.library ? 12 : 6)
    }.width('100%').constraintSize({ minHeight: this.library ? this.layout().libraryHeight : 0,
      maxHeight: this.library ? this.layout().libraryHeight : this.layout().maxBodyHeight })
      .align(Alignment.TopStart).scrollBar(BarState.Auto)
  }

  @Builder
  private LibraryDialog() {
    Column() {
      this.LibraryHeader()
      this.ShapeGrid()
      if (this.layout().inlineStyles) {
        Divider().color(themeTokens(this.dark).stroke)
        this.StyleRow()
      }
    }.width(this.layout().width).id('ink-shape-library')
      .backgroundColor(themeTokens(this.dark).surface).borderRadius(20).clip(true)
      .border({ width: 0.7, radius: 20, color: themeTokens(this.dark).toolPanelBorder })
      .shadow({ radius: 28, color: '#35000000', offsetY: 8 }).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  @Builder
  private QuickPicker() {
    Column() {
      if (!this.aboveToolbar) {
        this.CompactBar()
        Divider().color(themeTokens(this.dark).stroke)
      }
      this.ShapeGrid()
      if (this.aboveToolbar) {
        Divider().color(themeTokens(this.dark).stroke)
        this.CompactBar()
      }
    }.width(this.layout().width).id('ink-shape-quick').backgroundColor(themeTokens(this.dark).surfaceAlt)
      .border({ width: 0.7, radius: 14, color: themeTokens(this.dark).toolPanelBorder }).borderRadius(14)
      .translate({ x: this.anchorShift() })
      .shadow({ radius: 18, color: '#24000000', offsetY: 5 }).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  build() {
    if (this.library) {
      this.LibraryDialog()
    } else {
      this.QuickPicker()
    }
  }
}
