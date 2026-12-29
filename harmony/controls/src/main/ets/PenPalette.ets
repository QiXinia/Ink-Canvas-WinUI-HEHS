// @parity src/InkCanvas.Controls/Controls/PenPalette.cs
// @parity src/InkCanvas.Controls/Controls/BoardPenPalette.cs
import { InkBrush, InkStroke, t } from '@inkcanvas/core';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import {
  HIGHLIGHTER_ALPHA_DEFAULT, HIGHLIGHTER_ALPHA_MAX, HIGHLIGHTER_ALPHA_MIN, HIGHLIGHTER_ALPHA_STEP,
  HIGHLIGHTER_COLORS, PEN_COLORS_DARK, PEN_COLORS_LIGHT, paletteWidthMaximum, PEN_WIDTH_MIN, PEN_WIDTH_STEP,
  packedSwatch, snap, taperKindForIndex, storedBrushWidth, swatchMatches
} from './PenPaletteCatalog';
import type { Swatch } from './PenPaletteCatalog';
import { ThemeTokens, themeTokens } from './ThemeTokens';
import { PenStyleGrid, InkStrokeSample } from './PenStyleGrid';

@Component
export struct InkBrushPicker {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop brush: InkBrush = InkBrush.Pen;
  onPick: (brush: InkBrush) => void = () => {};

  private label(brush: InkBrush): string {
    return t(brush === InkBrush.InkWash ? 'settings.writing.section.inkWash' :
      brush === InkBrush.Highlighter ? 'controls.penPalette.highlighterTitle' : 'app.toolHint.pen');
  }

  build() {
    Row({ space: 4 }) {
      ForEach([InkBrush.Pen, InkBrush.InkWash, InkBrush.Highlighter], (brush: InkBrush) => {
        Button({ type: ButtonType.Normal }) {
          Row({ space: 4 }) {
            IconGlyph({ symbol: '', fallback: '', size: 17, enabled: false, regular: this.regular, useIconFont: this.useIconFont,
              fluentCodepoint: brush === InkBrush.InkWash ? WindowsGlyph.PenWpf :
                brush === InkBrush.Highlighter ? WindowsGlyph.HighlightWpf : WindowsGlyph.Pen,
              color: this.brush === brush ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
            Text(this.label(brush)).fontSize(13).minFontSize(11).maxFontSize(13).maxLines(2)
              .textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(this.brush === brush ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          }.justifyContent(FlexAlign.Center)
        }.layoutWeight(1).height(44).padding({ left: 4, right: 4 }).borderRadius(7)
          .backgroundColor(this.brush === brush ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surface)
          .accessibilityText(this.label(brush)).accessibilitySelected(this.brush === brush)
          .bindTips(this.label(brush)).onClick(() => this.onPick(brush))
      }, (brush: InkBrush) => brush.toString())
    }.width('100%').padding(3).borderRadius(9).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }
}

@Component
export struct InkBrushSwatches {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop marker: boolean = false;
  @Prop lightColorScheme: boolean = false;
  @Prop selected: number = 0xFF000000;
  onColor: (packed: number) => void = () => {};
  onToggleScheme: () => void = () => {};

  private swatches(): Swatch[] {
    return this.marker ? HIGHLIGHTER_COLORS : this.lightColorScheme ? PEN_COLORS_LIGHT : PEN_COLORS_DARK;
  }

  build() {
    Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Center }) {
      if (!this.marker) {
        Button({ type: ButtonType.Normal }) {
          Column({ space: 1 }) {
            IconGlyph({ symbol: '', fallback: '', size: 16, enabled: false, regular: this.regular, useIconFont: this.useIconFont,
              fluentCodepoint: WindowsGlyph.Brightness, color: themeTokens(this.dark).textPrimary })
            Text(t(this.lightColorScheme ? 'controls.colorPalette.light' : 'controls.colorPalette.dark'))
              .fontSize(10).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(themeTokens(this.dark).textPrimary)
          }.justifyContent(FlexAlign.Center).width(38).height(38)
            .border({ width: 1, radius: 19, color: themeTokens(this.dark).stroke })
        }.width('20%').height(46).padding(0).backgroundColor(Color.Transparent)
          .bindTips(t('controls.colorPalette.switchSchemeNoCustom'))
          .accessibilityText(t('controls.colorPalette.switchSchemeNoCustom')).onClick(() => this.onToggleScheme())
      }
      ForEach(this.swatches(), (swatch: Swatch) => {
        Button({ type: ButtonType.Normal }) {
          Stack() {
            Row().width(this.marker ? '88%' : 38).height(this.marker ? 35 : 38)
              .backgroundColor('rgb(' + swatch.R + ',' + swatch.G + ',' + swatch.B + ')')
              .border({ width: 1, radius: this.marker ? 6 : 19, color: '#35000000' })
              .borderRadius(this.marker ? 6 : 19)
            if (swatchMatches(packedSwatch(swatch), this.selected)) {
              IconGlyph({ symbol: 'checkmark', fallback: '', size: 20, enabled: true, regular: this.regular, useIconFont: this.useIconFont,
                fluentCodepoint: WindowsGlyph.CheckMark, color: swatch.R * 0.3 + swatch.G * 0.59 + swatch.B * 0.11 > 162 ?
                  '#FF111111' : '#FFFFFFFF' })
            }
          }.width('100%').height('100%')
        }.width(this.marker ? '33.33%' : '20%').height(46).padding(0).borderRadius(7)
          .backgroundColor(Color.Transparent).bindTips(t(swatch.LabelKey)).accessibilityText(t(swatch.LabelKey))
          .accessibilitySelected(swatchMatches(packedSwatch(swatch), this.selected))
          .onClick(() => this.onColor(packedSwatch(swatch)))
      }, (swatch: Swatch) => swatch.Name + ':' + packedSwatch(swatch))
    }.width('100%')
  }
}

@Component
export struct PenNibRow {
  @Prop dark: boolean = false;
  @Prop penNib: number = 0;
  @Prop uiScale: number = 1;
  onNib: (index: number) => void = () => {};

  build() {
    Row({ space: 4 }) {
      Text(t('controls.penPalette.nib')).fontSize(13 * this.uiScale).fontColor(themeTokens(this.dark).textPrimary)
        .constraintSize({ maxWidth: '23%' }).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      ForEach([0, 1], (nib: number) => {
        Button({ type: ButtonType.Normal }) {
          Row({ space: 6 }) {
            Row().width(14).height(nib === 0 ? 14 : 8).borderRadius(7).rotate({ angle: nib === 0 ? 0 : -45 })
              .backgroundColor(this.penNib === nib ? Color.White : themeTokens(this.dark).textPrimary)
            Text(t(nib === 0 ? 'controls.penPalette.round' : 'controls.penPalette.slantedEllipse'))
              .fontSize(12 * this.uiScale).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(this.penNib === nib ? Color.White : themeTokens(this.dark).textPrimary)
          }
        }.layoutWeight(1).height(44).padding(2)
          .border({ width: 0.7, radius: 6, color: this.penNib === nib ? '#FF0067C0' : themeTokens(this.dark).stroke })
          .backgroundColor(this.penNib === nib ? '#FF0067C0' : themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t(nib === 0 ? 'controls.penPalette.round' : 'controls.penPalette.slantedEllipse'))
          .accessibilitySelected(this.penNib === nib).onClick(() => this.onNib(nib))
      }, (nib: number) => nib.toString())
    }.width('100%')
  }
}

@Component
export struct PenPalette {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop @Watch('brushChanged') brush: InkBrush = InkBrush.Pen;
  @Prop dark: boolean = true;
  @Prop lightColorScheme: boolean = false;
  @Prop widthMenu: number = 5;
  @Prop markerWidth: number = 30;
  @Prop availableHeight: number = 620;
  @Prop availableWidth: number = 360;
  @Prop board: boolean = false;
  @Prop pinned: boolean = false;
  @Prop nibMode: boolean = false;
  @Prop recognize: boolean = false;
  @Prop showReaderSmartScript: boolean = false;
  @Prop readerSmartScript: boolean = false;
  @State private activeWidth: number = -1;
  @State private activeMarker: number = -1;
  @State private activeAlpha: number = -1;
  @Prop alpha: number = HIGHLIGHTER_ALPHA_DEFAULT;
  @Prop taperIndex: number = 0;
  @Prop penColor: number = 0xFF000000;
  @Prop markerColor: number = 0xFFEAB308;
  @Prop inkWashColor: number = 0xFF000000;
  @Prop uiScale: number = 1;
  @Prop showNibToggler: boolean = false;
  @Prop penNib: number = 0;
  paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => void = () => {};
  private readonly scroll: Scroller = new Scroller();
  onBrush: (brush: InkBrush) => void = () => {};
  onColor: (packed: number) => void = () => {};
  onWidth: (storedWidth: number, marker: boolean) => void = () => {};
  onAlpha: (alpha: number) => void = () => {};
  onTaper: (kind: number) => void = () => {};
  onToggleScheme: () => void = () => {};
  onNib: (nib: number) => void = () => {};
  onPin: () => void = () => {};
  onNibMode: (value: boolean) => void = () => {};
  onRecognition: (value: boolean) => void = () => {};
  onReaderSmartScript: (value: boolean) => void = () => {};
  onClose: () => void = () => {};

  private tokens(): ThemeTokens { return themeTokens(this.dark); }

  private wide(): boolean {
    return this.board && this.availableWidth >= 748 && this.availableHeight >= 350;
  }

  private font(size: number): number {
    return size * Math.max(0.95, Math.min(1.2, this.uiScale));
  }

  private selectedColor(marker: boolean): number {
    return marker ? this.markerColor : this.brush === InkBrush.InkWash ? this.inkWashColor : this.penColor;
  }

  private brushChanged(): void {
    this.activeWidth = -1;
    this.activeMarker = -1;
    this.activeAlpha = -1;
    this.scroll.scrollEdge(Edge.Top);
  }

  private liveWidth(marker: boolean): number {
    if (marker) return this.activeMarker >= 0 ? this.activeMarker : this.markerWidth;
    return this.activeWidth >= 0 ? this.activeWidth : this.widthMenu;
  }

  @Builder
  private Glyph(code: number, size: number, tint: string) {
    IconGlyph({ symbol: code === WindowsGlyph.Close ? 'xmark' : '', fallback: '', size: size, color: tint, enabled: true,
      fluentCodepoint: code, regular: this.regular, useIconFont: this.useIconFont })
  }

  @Builder
  private TitleBand() {
    Row({ space: 4 }) {
      this.Glyph(WindowsGlyph.PenWpf, 21, this.tokens().textPrimary)
      Text(t('controls.penPalette.inkOptionsTitle'))
        .fontSize(this.font(17)).fontWeight(FontWeight.Medium).fontColor(this.tokens().textPrimary)
        .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).padding({ left: 5 })
      Button({ type: ButtonType.Normal }) {
        this.Glyph(this.pinned ? WindowsGlyph.Unpin : WindowsGlyph.Pin, 19,
          this.pinned ? this.tokens().accent : this.tokens().textPrimary)
      }.width(46).height(46).padding(0).borderRadius(7)
        .backgroundColor(this.pinned ? this.tokens().accentSoft : Color.Transparent)
        .accessibilityText(t(this.pinned ? 'controls.popupHeader.unpinTooltip' : 'controls.popupHeader.pin'))
        .bindTips(t(this.pinned ? 'controls.popupHeader.unpinTooltip' : 'controls.popupHeader.pin'))
        .onClick(() => this.onPin())
      Button({ type: ButtonType.Normal }) {
        this.Glyph(WindowsGlyph.Close, 19, this.tokens().textPrimary)
      }.width(46).height(46).padding(0).borderRadius(7).backgroundColor(Color.Transparent)
        .accessibilityText(t('dialogs.common.close')).onClick(() => this.onClose())
    }.width('100%').padding({ left: 16, right: 6, top: 5, bottom: 5 })
  }


  @Builder
  private WidthRow(marker: boolean) {
    Row({ space: 6 }) {
      Text(t('controls.penPalette.width')).fontSize(this.font(13)).fontColor(this.tokens().textPrimary)
        .constraintSize({ maxWidth: '34%' }).maxLines(2)
      Slider({ value: this.liveWidth(marker), min: PEN_WIDTH_MIN,
        max: paletteWidthMaximum(marker, this.taperIndex), step: PEN_WIDTH_STEP })
        .layoutWeight(1).selectedColor(this.tokens().accent)
        .accessibilityText(marker ? t('controls.penPalette.highlighterWidthHelp') :
          this.taperIndex === 7 ? t('controls.penPalette.waterInkWidthHelp') : t('controls.penPalette.penWidthHelp'))
        .onChange((value: number, mode: SliderChangeMode) => {
          const snapped = snap(value, PEN_WIDTH_MIN, PEN_WIDTH_STEP);
          const end = mode === SliderChangeMode.End || mode === SliderChangeMode.Click;
          if (marker) this.activeMarker = end ? -1 : snapped;
          else this.activeWidth = end ? -1 : snapped;
          if (end) this.onWidth(storedBrushWidth(snapped, marker, this.taperIndex), marker);
        })
      Text(Math.round(this.liveWidth(marker)).toString()).fontSize(this.font(13))
        .fontColor(this.tokens().textPrimary).width(31).textAlign(TextAlign.End)
    }.width('100%').height(44)
  }

  @Builder
  private AlphaRow() {
    Row({ space: 6 }) {
      Text(t('controls.penPalette.opacity')).fontSize(this.font(13)).fontColor(this.tokens().textPrimary)
        .constraintSize({ maxWidth: '34%' }).maxLines(2)
      Slider({ value: this.activeAlpha >= 0 ? this.activeAlpha : this.alpha,
        min: HIGHLIGHTER_ALPHA_MIN, max: HIGHLIGHTER_ALPHA_MAX, step: HIGHLIGHTER_ALPHA_STEP })
        .layoutWeight(1).selectedColor(this.tokens().accent)
        .accessibilityText(t('controls.penPalette.highlighterOpacity'))
        .onChange((value: number, mode: SliderChangeMode) => {
          const snapped = snap(value, HIGHLIGHTER_ALPHA_MIN, HIGHLIGHTER_ALPHA_STEP);
          if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) {
            this.activeAlpha = -1;
            this.onAlpha(snapped);
          } else this.activeAlpha = snapped;
        })
      Text(Math.round((this.activeAlpha >= 0 ? this.activeAlpha : this.alpha) * 100 / 255) + '%')
        .fontSize(this.font(13)).fontColor(this.tokens().textPrimary).width(44).textAlign(TextAlign.End)
    }.width('100%').height(44)
  }

  @Builder
  private SwitchItem(title: string, value: boolean, change: (checked: boolean) => void) {
    Row({ space: 4 }) {
      Text(title).fontSize(12).fontColor(this.tokens().textPrimary).maxLines(2)
        .textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
      Toggle({ type: ToggleType.Switch, isOn: value }).selectedColor(this.tokens().accent)
        .accessibilityText(title).onChange((on: boolean) => change(on))
    }.height(44).layoutWeight(1)
  }

  @Builder
  private Preview(marker: boolean) {
    InkStrokeSample({ colorValue: this.selectedColor(marker), styleIndex: this.taperIndex, nib: this.penNib,
      marker: marker, thickness: storedBrushWidth(this.liveWidth(marker), marker, this.taperIndex),
      alphaValue: this.activeAlpha >= 0 ? this.activeAlpha : this.alpha, dark: this.dark, paint: this.paint })
  }

  @Builder
  private PenControls() {
    Column({ space: 6 }) {
      if (this.showReaderSmartScript && this.brush === InkBrush.Pen) {
        Row({ space: 10 }) {
          Column({ space: 3 }) {
            Text(t('app.smartScript.readerTitle')).fontSize(this.font(14)).fontWeight(FontWeight.Medium)
              .fontColor(this.tokens().textPrimary).width('100%')
            Text(t('app.smartScript.readerHint')).fontSize(this.font(12)).fontColor(this.tokens().textSecondary).width('100%')
          }.layoutWeight(1)
          Toggle({ type: ToggleType.Switch, isOn: this.readerSmartScript }).selectedColor(this.tokens().accent)
            .accessibilityText(t('app.smartScript.readerTitle')).onChange((enabled: boolean) => this.onReaderSmartScript(enabled))
        }.width('100%').constraintSize({ minHeight: 44 }).padding({ left: 8, right: 8, top: 6, bottom: 6 })
          .borderRadius(8).backgroundColor(this.tokens().surface)
      }
      if (this.brush === InkBrush.Pen && (this.showNibToggler || this.board)) {
        Row({ space: 12 }) {
          if (this.showNibToggler) {
            this.SwitchItem(t('controls.boardPenPalette.nibMode'), this.nibMode, this.onNibMode)
          }
          if (this.board) {
            this.SwitchItem(t('controls.boardPenPalette.inkRecognition'), this.recognize, this.onRecognition)
          }
        }.width('100%')
      }
      this.WidthRow(false)
      if (this.brush === InkBrush.Pen) {
        PenNibRow({ dark: this.dark, penNib: this.penNib, uiScale: this.font(1), onNib: (index: number) => this.onNib(index) })
      }
      this.Preview(false)
    }.width('100%')
  }

  @Builder
  private MarkerControls() {
    Column({ space: 6 }) {
      this.WidthRow(true)
      this.AlphaRow()
      this.Preview(true)
    }.width('100%')
  }

  @Builder
  private BrushControls() {
    if (this.brush === InkBrush.Highlighter) this.MarkerControls()
    else this.PenControls()
  }

  @Builder
  private BrushDetails() {
    if (this.brush === InkBrush.Highlighter) {
      InkBrushSwatches({ useIconFont: this.useIconFont, dark: this.dark, marker: true,
        selected: this.markerColor, onColor: this.onColor })
    } else {
      InkBrushSwatches({ useIconFont: this.useIconFont, dark: this.dark, marker: false,
        lightColorScheme: this.lightColorScheme, selected: this.selectedColor(false),
        onColor: this.onColor, onToggleScheme: this.onToggleScheme })
      if (this.brush === InkBrush.Pen) {
        PenStyleGrid({ current: this.taperIndex, dark: this.dark, paint: this.paint, ordinaryOnly: true,
          choose: (index: number) => { this.activeWidth = -1; this.onTaper(taperKindForIndex(index)); } })
      }
    }
  }

  build() {
    Column() {
      this.TitleBand()
      InkBrushPicker({ dark: this.dark, useIconFont: this.useIconFont, brush: this.brush, onPick: this.onBrush })
        .margin({ left: 12, right: 12, bottom: 4 })
      Scroll(this.scroll) {
        if (this.wide()) {
          Row({ space: 16 }) {
            Column({ space: 4 }) {
              this.BrushControls()
            }.layoutWeight(1)
            Column({ space: 4 }) {
              this.BrushDetails()
            }.layoutWeight(1)
          }.alignItems(VerticalAlign.Top).padding({ left: 14, right: 14, top: 6, bottom: 12 }).width('100%')
        } else {
          Column({ space: 6 }) {
            this.BrushControls()
            this.BrushDetails()
          }.padding({ left: 14, right: 14, top: 6, bottom: 12 }).width('100%')
        }
      }.width('100%').constraintSize({ maxHeight: Math.max(64, this.availableHeight - 114) })
        .scrollBar(BarState.Auto).align(Alignment.TopStart)
    }.width(this.wide() ? 674 : 376)
      .constraintSize({ maxWidth: Math.max(200, this.availableWidth - 24) })
      .backgroundColor(this.tokens().surfaceAlt)
      .border({ width: 0.8, radius: 12, color: this.tokens().stroke }).borderRadius(12)
      .shadow({ radius: 18, color: '#2A000000', offsetY: 5 })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).clip(true)
  }
}
