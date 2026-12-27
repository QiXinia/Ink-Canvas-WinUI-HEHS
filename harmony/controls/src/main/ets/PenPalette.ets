// @parity src/InkCanvas.Controls/Controls/PenPalette.cs
import { LengthMetrics } from '@kit.ArkUI';
import { t } from '@inkcanvas/core';
import {
  HIGHLIGHTER_ALPHA_DEFAULT,
  HIGHLIGHTER_ALPHA_MAX,
  HIGHLIGHTER_ALPHA_MIN,
  HIGHLIGHTER_ALPHA_STEP,
  HIGHLIGHTER_COLORS,
  PEN_COLORS_DARK,
  PEN_COLORS_LIGHT,
  paletteWidthMaximum,
  PEN_WIDTH_MIN,
  PEN_WIDTH_STEP,
  packedSwatch,
  quickTaperStyleForIndex,
  snap,
  taperKindForIndex,
  storedBrushWidth,
  swatchMatches
} from './PenPaletteCatalog';
import type { Swatch } from './PenPaletteCatalog';
import { ThemeTokens, themeTokens } from './ThemeTokens';

const PALETTE_TARGET_SIZE = 44;

@Component
export struct PenPalette {
  @Prop highlighter: boolean = false;
  @Prop dark: boolean = true;
  @Prop lightColorScheme: boolean = false;
  @Prop widthMenu: number = 5;
  @Prop availableHeight: number = 620;
  @State private activeWidth: number = -1;
  @Prop alpha: number = HIGHLIGHTER_ALPHA_DEFAULT;
  @Prop taperIndex: number = 0;
  @Prop currentPacked: number = 0xFF000000;
  @Prop uiScale: number = 1;
  @Prop materialBlur: boolean = false;
  @Prop showNibToggler: boolean = false;
  @Prop penNib: number = 0;
  onColor: (packed: number) => void = (packed: number) => {
    void packed;
  };
  onWidth: (storedWidth: number) => void = (storedWidth: number) => {
    void storedWidth;
  };
  onAlpha: (alpha: number) => void = (alpha: number) => {
    void alpha;
  };
  onTaper: (kind: number) => void = (kind: number) => {
    void kind;
  };
  onToggleScheme: () => void = () => {
  };
  onNib: (nib: number) => void = (nib: number) => {
    void nib;
  };
  onClose: () => void = () => {
  };

  private tokens(): ThemeTokens {
    return themeTokens(this.dark);
  }

  private font(size: number): number {
    return Math.max(12, size * this.uiScale);
  }

  private targetSize(): number {
    return Math.max(PALETTE_TARGET_SIZE, PALETTE_TARGET_SIZE * this.uiScale);
  }

  private swatches(): Swatch[] {
    if (this.highlighter) {
      return HIGHLIGHTER_COLORS;
    }
    return this.lightColorScheme ? PEN_COLORS_LIGHT : PEN_COLORS_DARK;
  }

  private isSelected(swatch: Swatch): boolean {
    const packed = packedSwatch(swatch);
    return swatchMatches(packed, this.currentPacked);
  }

  build() {
    Column() {
      this.TitleBand()
      Scroll() {
        Column({ space: 10 * this.uiScale }) {
          if (!this.highlighter) {
            this.TaperRow()
            this.WidthRow()
            if (this.showNibToggler) {
              this.NibRow()
            }
            this.ColorGrid()
          } else {
            this.AlphaRow()
            this.ColorGrid()
            this.WidthRow()
            Text(t('controls.penPalette.originalRangeHelp'))
              .fontSize(this.font(12))
              .fontColor(this.tokens().textSecondary)
              .width('100%')
          }
        }
        .padding(12 * this.uiScale)
      }.width('100%').constraintSize({ maxHeight: Math.max(64, this.availableHeight - this.targetSize() - 20) })
    }
    .width(this.highlighter ? Math.max(208, 208 * this.uiScale) : Math.max(264, 264 * this.uiScale))
    .constraintSize({ maxWidth: '90%' })
    .backgroundColor(this.tokens().floatBarBackground)
    .backgroundBlurStyle(this.materialBlur ? BlurStyle.Thin : BlurStyle.NONE)
    .border({ width: 1, color: this.tokens().toolPanelBorder })
    .borderRadius(8 * this.uiScale)
  }

  // 笔尖模式切换（圆/椭圆45°），由设置 isEnableDisPlayNibModeToggler 控制显示。
  @Builder
  NibRow() {
    Flex({
      wrap: FlexWrap.Wrap,
      alignItems: ItemAlign.Center,
      space: { main: LengthMetrics.vp(8 * this.uiScale), cross: LengthMetrics.vp(4) }
    }) {
      Text(t('controls.penPalette.nib'))
        .fontSize(this.font(12))
        .fontColor(this.tokens().textSecondary)
      ForEach([0, 1], (nib: number) => {
        Text(nib === 0 ? t('controls.penPalette.round') : t('controls.penPalette.slantedEllipse'))
          .fontSize(this.font(12))
          .fontColor(this.penNib === nib ? Color.White : this.tokens().textPrimary)
          .backgroundColor(this.penNib === nib ? '#FF0067C0' : this.tokens().surfaceAlt)
          .padding({ left: 10 * this.uiScale, right: 10 * this.uiScale })
          .constraintSize({ minWidth: this.targetSize(), minHeight: this.targetSize() })
          .textAlign(TextAlign.Center)
          .borderRadius(4 * this.uiScale)
          .onClick(() => {
            this.onNib(nib);
          })
      }, (nib: number) => nib.toString())
    }
    .width('100%')
  }

  @Builder
  TitleBand() {
    Row() {
      Text(this.highlighter ? t('controls.penPalette.highlighterTitle') : t('controls.penPalette.inkOptionsTitle'))
        .fontSize(this.font(14))
        .fontWeight(FontWeight.Medium)
        .fontColor(this.tokens().textPrimary)
        .layoutWeight(1)
      Text('×')
        .fontSize(this.font(14))
        .fontColor(this.tokens().textSecondary)
        .constraintSize({ minWidth: this.targetSize(), minHeight: this.targetSize() })
        .textAlign(TextAlign.Center)
        .onClick(() => {
          this.onClose();
        })
    }
    .width('100%')
    .padding({ left: 15 * this.uiScale, right: 15 * this.uiScale, top: 5 * this.uiScale, bottom: 5 * this.uiScale })
    .backgroundColor(Color.Transparent)
    .borderRadius({ topLeft: 8 * this.uiScale, topRight: 8 * this.uiScale })
  }

  @Builder
  TaperRow() {
    Flex({
      wrap: FlexWrap.Wrap,
      alignItems: ItemAlign.Center,
      space: { main: LengthMetrics.vp(6 * this.uiScale), cross: LengthMetrics.vp(4) }
    }) {
      Text(t('controls.penPalette.inkStyle'))
        .fontSize(this.font(14))
        .fontColor(this.tokens().textPrimary)
      ForEach([
        t('controls.penPalette.taper.dot'),
        t('controls.penPalette.taper.velocity'),
        t('controls.penPalette.taper.off'),
        t('controls.penPalette.taper.natural'),
        t('settings.inkOptions.style.inkWash')
      ], (label: string, index: number) => {
        Text(label)
          .fontSize(this.font(13))
          .fontColor(this.taperIndex === quickTaperStyleForIndex(index) ? Color.White : this.tokens().textPrimary)
          .backgroundColor(this.taperIndex === quickTaperStyleForIndex(index) ? this.tokens().accent : Color.Transparent)
          .borderRadius(4 * this.uiScale)
          .padding({ left: 8 * this.uiScale, right: 8 * this.uiScale, top: 4 * this.uiScale, bottom: 4 * this.uiScale })
          .constraintSize({ minWidth: this.targetSize(), minHeight: this.targetSize() })
          .textAlign(TextAlign.Center)
          .onClick(() => {
            this.onTaper(taperKindForIndex(quickTaperStyleForIndex(index)));
          })
      }, (label: string) => label)
    }
    .width('100%')
  }

  @Builder
  WidthRow() {
    Row() {
      Text(t('controls.penPalette.width'))
        .fontSize(this.font(14))
        .fontColor(this.tokens().textPrimary)
        .margin({ right: 10 * this.uiScale })
      Slider({
        value: this.widthMenu,
        min: PEN_WIDTH_MIN,
        max: paletteWidthMaximum(this.highlighter, this.taperIndex),
        step: PEN_WIDTH_STEP
      })
        .layoutWeight(1)
        .accessibilityText(this.highlighter ? t('controls.penPalette.highlighterWidthHelp') :
          this.taperIndex === 7 ? t('controls.penPalette.waterInkWidthHelp') : t('controls.penPalette.penWidthHelp'))
        .onChange((value: number, mode: SliderChangeMode) => {
          const snapped = snap(value, PEN_WIDTH_MIN, PEN_WIDTH_STEP);
          if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) {
            this.activeWidth = -1;
            this.onWidth(storedBrushWidth(snapped, this.highlighter, this.taperIndex));
          } else this.activeWidth = snapped;
        })
      Text(Math.round(this.activeWidth >= 0 ? this.activeWidth : this.widthMenu).toString())
        .fontSize(this.font(14))
        .fontColor(this.tokens().textPrimary)
        .width(32 * this.uiScale)
        .textAlign(TextAlign.End)
    }
    .width('100%')
    .height(this.targetSize())
  }

  @Builder
  AlphaRow() {
    Row() {
      Text(t('controls.penPalette.opacity'))
        .fontSize(this.font(14))
        .fontColor(this.tokens().textPrimary)
        .margin({ right: 10 * this.uiScale })
      Slider({
        value: this.alpha,
        min: HIGHLIGHTER_ALPHA_MIN,
        max: HIGHLIGHTER_ALPHA_MAX,
        step: HIGHLIGHTER_ALPHA_STEP
      })
        .layoutWeight(1)
        .onChange((value: number) => {
          this.onAlpha(snap(value, HIGHLIGHTER_ALPHA_MIN, HIGHLIGHTER_ALPHA_STEP));
        })
      Text(Math.round(this.alpha).toString())
        .fontSize(this.font(14))
        .fontColor(this.tokens().textPrimary)
        .width(32 * this.uiScale)
        .textAlign(TextAlign.End)
    }
    .width('100%')
    .height(this.targetSize())
  }

  @Builder
  ColorGrid() {
    Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Center }) {
      if (!this.highlighter) {
        Column() {
          Text(this.lightColorScheme ? t('controls.colorPalette.shortDark') : t('controls.colorPalette.shortLight'))
            .fontSize(this.font(14))
            .fontColor(this.tokens().textPrimary)
          Text(this.lightColorScheme ? t('controls.colorPalette.dark') : t('controls.colorPalette.light'))
            .fontSize(this.font(12))
            .fontColor(this.tokens().textSecondary)
        }
        .width(this.targetSize())
        .height(this.targetSize())
        .margin(2 * this.uiScale)
        .justifyContent(FlexAlign.Center)
        .border({ width: 1.5, color: this.tokens().floatBarBorder })
        .borderRadius(this.targetSize() / 2)
        .onClick(() => {
          this.onToggleScheme();
        })
      }
      ForEach(this.swatches(), (swatch: Swatch) => {
        Stack() {
          Column()
            .width(40 * this.uiScale)
            .height(40 * this.uiScale)
            .backgroundColor(CanvasInkRendererStyle(swatch))
            .border({ width: 1, color: this.tokens().floatBarBorder })
            .borderRadius(20 * this.uiScale)
          if (this.isSelected(swatch)) {
            Text('✓')
            .fontSize(this.font(16))
              .fontColor(swatch.Name === 'white' ? Color.Black : Color.White)
          }
        }
        .width(this.targetSize())
        .height(this.targetSize())
        .onClick(() => {
          this.onColor(packedSwatch(swatch));
        })
      }, (swatch: Swatch) => swatch.Name)
    }
    .width('100%')
  }
}

function CanvasInkRendererStyle(swatch: Swatch): string {
  return 'rgb(' + swatch.R + ',' + swatch.G + ',' + swatch.B + ')';
}
