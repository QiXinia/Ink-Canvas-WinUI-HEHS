import { t } from '@inkcanvas/core';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { selectionActions } from './MobileLayout';
import { themeTokens } from './ThemeTokens';
import { panelBackground, panelBlurStyle } from './PanelStyle';
import { packedSwatch, PEN_COLORS_DARK, Swatch } from './PenPaletteCatalog';

@Component
export struct SelectionBar {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop enableBlur: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop widthVp: number = 344;
  @Prop cloneMode: boolean = false;
  @Prop hasInk: boolean = true;
  @Prop hasHandwriting: boolean = false;
  @Prop canExport: boolean = false;
  @Prop canRaise: boolean = false;
  @Prop canLower: boolean = false;
  @Prop @Watch('resetMenu') historyRevision: number = 0;
  @Link characterSpacing: number;
  @Link lineSpacing: number;
  @State private group: string = '';
  onCommand: (key: string) => void = () => {};
  onArrange: (layer: number) => void = () => {};
  onColor: (packed: number) => void = () => {};

  private foreground(key: string): string {
    if (key === 'delete') return this.dark ? '#FFFFB4AB' : '#FFB42318';
    if (key === 'clone' && this.cloneMode) return '#FFFFFFFF';
    return themeTokens(this.dark).textPrimary;
  }

  private activate(key: string): void {
    if (key === '') {
      if (this.group === 'scriptCharacters' || this.group === 'scriptLines' || this.group === 'scriptStyles') this.group = 'smartScript';
      else if (this.group === 'smartScript' || this.group === 'transform') this.group = 'more';
      else this.group = '';
    } else if (key === 'colors' || key === 'more' || key === 'smartScript' || key === 'scriptCharacters' ||
      key === 'scriptLines' || key === 'scriptStyles' || key === 'transform') {
      this.group = key;
    } else this.onCommand(key);
  }

  private resetMenu(): void {
    this.group = '';
  }

  private barWidth(): number {
    const compactScript = this.group === 'smartScript' || this.group === 'scriptCharacters' ||
      this.group === 'scriptLines' || this.group === 'scriptStyles';
    return compactScript ? Math.min(this.widthVp, 386) : this.widthVp;
  }

  @Builder
  private Item(key: string, label: string, glyph: number, fallback: string) {
    Row({ space: 6 }) {
      if (key === 'clone') {
        Stack() {
          Row().width(15).height(15).border({ color: this.foreground(key), width: 1.6, radius: 3 })
            .offset({ x: -3, y: -3 })
          Row().width(15).height(15).border({ color: this.foreground(key), width: 1.6, radius: 3 })
            .backgroundColor(this.cloneMode ? '#FF0067C0' : themeTokens(this.dark).surface).offset({ x: 3, y: 3 })
        }.width(24).height(24)
      } else if (key === 'thicker' || key === 'thinner') {
        Column({ space: 3 }) {
          Row().width(22).height(key === 'thicker' ? 5 : 2).backgroundColor(this.foreground(key)).borderRadius(3)
          Text(fallback).fontSize(16).lineHeight(16).fontWeight(FontWeight.Medium).fontColor(this.foreground(key))
        }
      } else if (key === 'colors') {
        Row({ space: 2 }) {
          ForEach(['#FFEA580C', '#FF16A34A', '#FF2563EB'], (hex: string) => {
            Row().height(20).width(6).backgroundColor(hex).borderRadius(3)
          }, (hex: string) => hex)
        }.rotate({ angle: 18 })
      } else {
        IconGlyph({ symbol: '', fallback: fallback, size: 21, color: this.foreground(key), enabled: false,
          fluentCodepoint: glyph, regular: this.regular, useIconFont: this.useIconFont })
      }
      if (this.widthVp >= 590 && ['clone', 'delete', 'colors', 'more'].includes(key)) {
        Text(label).fontSize(13).fontColor(this.foreground(key)).maxLines(1)
          .constraintSize({ maxWidth: 54 }).textOverflow({ overflow: TextOverflow.Ellipsis })
      }
    }.height(48).padding({ left: 10, right: 10 }).constraintSize({ minWidth: 48 }).justifyContent(FlexAlign.Center)
      .backgroundColor(key === 'clone' && this.cloneMode ? '#FF0067C0' : Color.Transparent).borderRadius(10)
      .accessibilityText(label).bindTips(label).focusable(true).onClick(() => this.activate(key))
  }

  @Builder
  private CloneButton() {
    this.Item('clone', this.cloneMode ? t('app.selection.cloneOn') : t('controls.selectionToolbar.clone'), 0, '⧉')
  }

  @Builder
  private ColorsButton() {
    this.Item('colors', t('modules.infinite.pens.inkColor'), 0, '')
  }

  @Builder
  private WidthButtons() {
    this.Item('thicker', t('controls.selectionToolbar.thicker'), 0, '+')
    this.Item('thinner', t('controls.selectionToolbar.thinner'), 0, '−')
  }

  @Builder
  private DeleteButton() {
    this.Item('delete', t('controls.selectionToolbar.delete'), WindowsGlyph.Delete, '×')
  }

  @Builder
  private Arrange(layer: number, label: string, available: boolean) {
    Text(label).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center)
      .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      .height(48).padding({ left: 10, right: 10 }).constraintSize({ minWidth: 48, maxWidth: 126 })
      .enabled(available).focusable(available).opacity(available ? 1 : 0.38)
      .accessibilityText(label).bindTips(label).onClick(() => this.onArrange(layer))
  }

  @Builder
  private Palette() {
    Scroll() {
      Row() {
        ForEach(PEN_COLORS_DARK, (swatch: Swatch) => {
          Row() {
            Row().width(26).height(26).backgroundColor('rgb(' + swatch.R + ',' + swatch.G + ',' + swatch.B + ')')
              .border({ radius: 13, width: 1, color: themeTokens(this.dark).stroke })
          }.width(48).height(48).justifyContent(FlexAlign.Center).accessibilityText(t(swatch.LabelKey))
            .focusable(true).bindTips(t(swatch.LabelKey))
            .onClick(() => { this.onColor(packedSwatch(swatch)); this.group = ''; })
        }, (swatch: Swatch) => swatch.Name)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  @Builder
  private More() {
    Scroll() {
      Row() {
        if (this.hasHandwriting) {
          this.SmartScriptButton()
        }
        this.PanelAction('transform', t('controls.selectionToolbar.transform'))
        if (this.canExport) this.PanelAction('selectionPng', t('controls.selectionToolbar.saveAsImage'))
        Button(t('controls.assistant.status.capturing')).height(44).fontSize(14)
          .constraintSize({ minWidth: 92, maxWidth: 146 }).margin({ left: 3, right: 3 })
          .onClick(() => { this.group = ''; this.onCommand('assistantSelection'); })
        if (!selectionActions(this.widthVp).clone) {
          this.CloneButton()
        }
        if (this.hasInk && !selectionActions(this.widthVp).colors) {
          this.ColorsButton()
        }
        if (!selectionActions(this.widthVp).remove) {
          this.DeleteButton()
        }
        if (this.hasInk) {
          if (!selectionActions(this.widthVp).widths) {
            this.WidthButtons()
          }
          this.Item('restore', t('controls.selectionToolbar.resetThickness'), WindowsGlyph.Undo, '↶')
        }
        this.Item('recognize', t('app.ai.recognizeQuestion'), WindowsGlyph.Agent, 'AI')
        if (this.canRaise) {
          this.Arrange(0, t('controls.selectionToolbar.bringToFront'), true)
          this.Arrange(1, t('controls.selectionToolbar.moveForward'), true)
        }
        if (this.canLower) {
          this.Arrange(2, t('controls.selectionToolbar.moveBackward'), true)
          this.Arrange(3, t('controls.selectionToolbar.sendToBack'), true)
        }
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  @Builder
  private TransformButton(key: string, caption: string, label: string) {
    Button(caption, { type: ButtonType.Normal }).constraintSize({ minWidth: 44 }).height(44).margin({ right: 3 })
      .padding({ left: 5, right: 5 }).borderRadius(8).fontSize(14)
      .fontColor(themeTokens(this.dark).accent).backgroundColor(themeTokens(this.dark).accentSoft)
      .accessibilityText(label).bindTips(label).onClick(() => this.activate(key))
  }

  @Builder
  private TransformActions() {
    Scroll() {
      Row() {
        this.TransformButton('selectionRotate:-90', '\u221290°', this.rotationLabel(-90))
        this.TransformButton('selectionRotate:90', '+90°', this.rotationLabel(90))
        this.TransformButton('selectionShrink', '80%', t('controls.selectionToolbar.shrink') + ' 80%')
        this.TransformButton('selectionEnlarge', '125%', t('controls.selectionToolbar.enlarge') + ' 125%')
        this.TransformButton('selectionFlipX', '\u2194', t('controls.selectionToolbar.flipHorizontal'))
        this.TransformButton('selectionFlipY', '\u2195', t('controls.selectionToolbar.flipVertical'))
        ForEach([-45, 45, -15, 15], (degrees: number) => {
          this.TransformButton('selectionRotate:' + degrees, (degrees > 0 ? '+' : '\u2212') + Math.abs(degrees) + '°',
            this.rotationLabel(degrees))
        }, (degrees: number) => String(degrees))
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  private rotationLabel(degrees: number): string {
    return t('controls.selectionToolbar.rotationAngle') + ' ' + t('controls.selectionToolbar.angleFormat', degrees);
  }

  @Builder
  private SmartScriptButton() {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        IconGlyph({ symbol: 'square_and_pencil', fallback: '✎', size: 20, color: themeTokens(this.dark).accent,
          enabled: false, fluentCodepoint: WindowsGlyph.PenWpf, regular: this.regular, useIconFont: this.useIconFont })
        Text(t('controls.selectionToolbar.smartScript')).fontSize(13).maxLines(2)
          .constraintSize({ maxWidth: 112 }).fontColor(themeTokens(this.dark).accent)
      }
    }.height(44).padding({ left: 10, right: 10 }).borderRadius(8)
      .margin({ right: 4 }).backgroundColor(themeTokens(this.dark).accentSoft)
      .accessibilityText(t('controls.selectionToolbar.smartScript'))
      .onClick(() => this.activate('smartScript'))
  }

  @Builder
  private SmartScriptActions() {
    Scroll() {
      Row() {
        this.PanelAction('smartScriptApply', t('controls.selectionToolbar.smartScriptApply'))
        this.PanelAction('scriptStyles', t('controls.selectionToolbar.style'))
        this.PanelAction('scriptCharacters', t('settings.writing.smartScript.characterSpacing'))
        this.PanelAction('scriptLines', t('settings.writing.smartScript.lineSpacing'))
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  @Builder
  private SmartScriptStyles() {
    Scroll() {
      Row() {
        this.PanelAction('scriptStyleNatural', t('controls.selectionToolbar.styleNatural'))
        this.PanelAction('scriptStylePrint', t('controls.selectionToolbar.stylePrint'))
        this.PanelAction('scriptStyleRunning', t('controls.selectionToolbar.styleRunning'))
        this.PanelAction('scriptStyleSoftBrush', t('controls.selectionToolbar.styleSoftBrush'))
        this.PanelAction('scriptStyleRounded', t('controls.selectionToolbar.styleRounded'))
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  @Builder
  private SmartScriptSpacingActions() {
    Row({ space: 4 }) {
      if (this.group === 'scriptCharacters') {
        this.ScriptRatio('scriptCharTighter', 85, t('controls.selectionToolbar.charTighter'))
        this.ScriptRatio('scriptCharStandard', 100, t('controls.selectionToolbar.charStandard'))
        this.ScriptRatio('scriptCharWider', 120, t('controls.selectionToolbar.charWider'))
      } else {
        this.ScriptRatio('scriptLineTighter', 88, t('controls.selectionToolbar.lineTighter'))
        this.ScriptRatio('scriptLineStandard', 100, t('controls.selectionToolbar.lineStandard'))
        this.ScriptRatio('scriptLineWider', 118, t('controls.selectionToolbar.lineWider'))
      }
    }.layoutWeight(1)
  }

  private spacingPercent(): number {
    return Math.round((this.group === 'scriptCharacters' ? this.characterSpacing : this.lineSpacing) * 100);
  }

  @Builder
  private ScriptRatio(key: string, value: number, label: string) {
    Button(value + '%', { type: ButtonType.Normal }).layoutWeight(1).height(44).padding({ left: 0, right: 0 })
      .fontSize(13).borderRadius(8).fontColor(this.spacingPercent() === value ? Color.White : themeTokens(this.dark).accent)
      .backgroundColor(this.spacingPercent() === value ? '#FF0067C0' : themeTokens(this.dark).accentSoft)
      .accessibilityText(label + ' ' + value + '%').accessibilitySelected(this.spacingPercent() === value).bindTips(label)
      .onClick(() => this.onCommand(key))
  }

  @Builder
  private PanelAction(key: string, label: string) {
    Button(label, { type: ButtonType.Normal }).height(44).fontSize(13)
      .margin({ left: 2, right: 2 }).padding({ left: 8, right: 8 })
      .borderRadius(8).fontColor(themeTokens(this.dark).accent)
      .backgroundColor(themeTokens(this.dark).accentSoft)
      .accessibilityText(label).onClick(() => this.activate(key))
  }

  @Builder
  private Toolbar() {
    Row() {
      if (this.group.length) {
        this.Item('', t('dialogs.common.back'), WindowsGlyph.PageLeft, '‹')
        if (this.group === 'colors' && this.hasInk) {
          this.Palette()
        } else if (this.group === 'transform') {
          this.TransformActions()
        } else if (this.group === 'smartScript' && this.hasHandwriting) {
          this.SmartScriptActions()
        } else if (this.group === 'scriptStyles' && this.hasHandwriting) {
          this.SmartScriptStyles()
        } else if ((this.group === 'scriptCharacters' || this.group === 'scriptLines') && this.hasHandwriting) {
          this.SmartScriptSpacingActions()
        } else {
          this.More()
        }
      } else {
        if (selectionActions(this.widthVp).clone) {
          this.CloneButton()
        }
        if (this.hasInk) {
          if (selectionActions(this.widthVp).colors) {
            this.ColorsButton()
          }
          if (selectionActions(this.widthVp).widths) {
            this.WidthButtons()
          }
        }
        if (selectionActions(this.widthVp).remove) {
          this.DeleteButton()
        }
        this.Item('more', t('modules.library.inspector.more'), WindowsGlyph.Tools, '…')
      }
      if (!this.group.length || selectionActions(this.widthVp).clone) {
        this.Item('clear', t('controls.selectionToolbar.cancel'), WindowsGlyph.Close, '×')
      }
    }.padding(4).justifyContent(FlexAlign.SpaceEvenly).width(this.barWidth()).height(56)
      .backgroundColor(panelBackground(this.dark, this.enableBlur)).backgroundBlurStyle(panelBlurStyle(this.enableBlur))
      .borderRadius(16).shadow(ShadowStyle.OUTER_DEFAULT_SM).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  build() {
    Row() {
      this.Toolbar()
    }.width(this.widthVp).justifyContent(FlexAlign.Center).hitTestBehavior(HitTestMode.Transparent)
  }
}
