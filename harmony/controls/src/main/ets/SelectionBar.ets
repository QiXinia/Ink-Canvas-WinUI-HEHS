import { t } from '@inkcanvas/core';
import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { parentSelectionPage, selectionActions } from './MobileLayout';
import type { SelectionActions } from './MobileLayout';
import { themeTokens } from './ThemeTokens';
import { panelBackground, panelBlurStyle } from './PanelStyle';
import { packedSwatch, PEN_COLORS_DARK, Swatch } from './PenPaletteCatalog';
import { SelectionLayerButton } from './SelectionLayerButton';

@Component
export struct SelectionBar {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop enableBlur: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop widthVp: number = 344;
  @Prop cloneMode: boolean = false;
  @Prop multiSelect: boolean = false;
  @Prop hasSelection: boolean = true;
  @Prop hasInk: boolean = true;
  @Prop hasHandwriting: boolean = false;
  @Prop canExport: boolean = false;
  @Prop arrangeAvailable: boolean[] = [false, false, false, false];
  @Prop advancedTransforms: boolean = false;
  @Prop @Watch('resetMenu') historyRevision: number = 0;
  @Link characterSpacing: number;
  @Link lineSpacing: number;
  @Link group: string;
  @Link primaryParent: string;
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
      this.group = parentSelectionPage(this.group, this.primaryParent);
    } else if (key === 'style' || key === 'layers' || key === 'colors' || key === 'more' || key === 'smartScript' || key === 'scriptCharacters' ||
      key === 'scriptLines' || key === 'scriptStyles' || key === 'transform') {
      if (key === 'style' || key === 'layers' || key === 'transform') {
        this.primaryParent = this.group === 'more' ? 'more' : '';
      }
      this.group = key;
    } else this.onCommand(key);
  }

  private resetMenu(): void {
    this.group = '';
    this.primaryParent = '';
  }

  private barWidth(): number {
    const compactScript = this.group === 'smartScript' || this.group === 'scriptCharacters' ||
      this.group === 'scriptLines' || this.group === 'scriptStyles';
    return compactScript ? Math.min(this.widthVp, 386) : this.widthVp;
  }

  private actions(): SelectionActions { return selectionActions(this.widthVp); }

  @Builder
  private Item(key: string, label: string, glyph: number) {
    Row({ space: 6 }) {
      ToolbarGlyph({ codepoint: glyph, iconSize: 22, color: this.foreground(key),
        regular: this.regular, useIconFont: this.useIconFont })
      if (this.widthVp >= 590 && ['style', 'transform', 'layers', 'delete'].includes(key)) {
        Text(label).fontSize(13).fontColor(this.foreground(key)).maxLines(1)
          .constraintSize({ maxWidth: 54 }).textOverflow({ overflow: TextOverflow.Ellipsis })
      }
    }.height(48).padding({ left: 9, right: 9 }).constraintSize({ minWidth: this.actions().cell }).justifyContent(FlexAlign.Center)
      .backgroundColor(key === 'clone' && this.cloneMode ? '#FF0067C0' : Color.Transparent).borderRadius(10)
      .accessibilityText(label).accessibilitySelected(key === 'clone' && this.cloneMode)
      .bindTips(label).focusable(true).onClick(() => this.activate(key))
  }

  @Builder
  private CloneButton() {
    this.Item('clone', this.cloneMode ? t('app.selection.cloneOn') : t('controls.selectionToolbar.clone'), WindowsGlyph.Copy)
  }

  @Builder
  private MultiSelectButton() {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 5 }) {
        ToolbarGlyph({ codepoint: WindowsGlyph.MultiselectLtr, iconSize: 22, symbol: 'square_dashed',
          color: this.multiSelect ? Color.White : themeTokens(this.dark).textPrimary,
          regular: this.regular, useIconFont: this.useIconFont })
        if (!this.hasSelection) {
          Text(t('controls.selectionPalette.multiSelect')).fontSize(13).fontColor(Color.White).maxLines(1)
            .layoutWeight(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
      }
    }.width(this.hasSelection ? this.actions().cell : '100%').height(48).padding({ left: 9, right: 9 }).borderRadius(10)
      .backgroundColor(this.multiSelect ? '#FF0067C0' : Color.Transparent)
      .id('SelectionBar-multiSelect').accessibilityText(t('controls.selectionPalette.multiSelect'))
      .accessibilitySelected(this.multiSelect).accessibilityDescription(t('controls.selectionPalette.multiSelectHint'))
      .bindTips(t('controls.selectionPalette.multiSelectHint')).onClick(() => this.onCommand('multiSelect'))
  }

  @Builder
  private ColorsButton() {
    this.Item('colors', t('modules.infinite.pens.inkColor'), WindowsGlyph.Color)
  }

  @Builder
  private WidthButtons() {
    this.Item('thicker', t('controls.selectionToolbar.thicker'), WindowsGlyph.Add)
    this.Item('thinner', t('controls.selectionToolbar.thinner'), WindowsGlyph.Subtract)
  }

  @Builder
  private DeleteButton() {
    this.Item('delete', t('controls.selectionToolbar.delete'), WindowsGlyph.Delete)
  }

  @Builder
  private Arrange(layer: number, label: string, icon: number) {
    SelectionLayerButton({ action: layer, label: label, glyph: icon, dark: this.dark,
      useIconFont: this.useIconFont, showLabel: this.widthVp >= 590, canArrange: this.arrangeAvailable[layer],
      onArrange: (action: number) => this.onArrange(action) })
  }

  @Builder
  private Layers() {
    Scroll() {
      Row() {
        this.Arrange(0, t('controls.selectionToolbar.bringToFront'), WindowsGlyph.PositionToFront)
        this.Arrange(1, t('controls.selectionToolbar.moveForward'), WindowsGlyph.PositionForward)
        this.Arrange(2, t('controls.selectionToolbar.moveBackward'), WindowsGlyph.PositionBackward)
        this.Arrange(3, t('controls.selectionToolbar.sendToBack'), WindowsGlyph.PositionToBack)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
  }

  @Builder
  private Style() {
    Scroll() {
      Row() {
        this.ColorsButton()
        this.WidthButtons()
        this.Item('restore', t('controls.selectionToolbar.resetThickness'), WindowsGlyph.Restart)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).layoutWeight(1)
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
            .onClick(() => this.onColor(packedSwatch(swatch)))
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
        if (this.hasInk && !this.actions().style) this.Item('style', t('controls.selectionToolbar.style'), WindowsGlyph.Color)
        if (!this.actions().transform) this.Item('transform', t('controls.selectionToolbar.transform'), WindowsGlyph.GestureRotate)
        if (!this.actions().layers) this.Item('layers', t('controls.selectionToolbar.layers'), WindowsGlyph.MapLayers)
        if (this.canExport) this.PanelAction('selectionPng', t('controls.selectionToolbar.saveAsImage'))
        Button(t('controls.assistant.status.capturing')).height(44).fontSize(14)
          .constraintSize({ minWidth: 92, maxWidth: 146 }).margin({ left: 3, right: 3 })
          .onClick(() => { this.group = ''; this.onCommand('assistantSelection'); })
        if (!this.actions().clone) {
          this.CloneButton()
        }
        if (!this.actions().remove) {
          this.DeleteButton()
        }
        this.Item('recognize', t('app.ai.recognizeQuestion'), WindowsGlyph.Assistant)
        if (!this.actions().close) this.Item('clear', t('controls.selectionToolbar.cancel'), WindowsGlyph.Close)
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
  private FlipButton(vertical: boolean) {
    Button({ type: ButtonType.Normal }) {
      Stack() {
        ToolbarGlyph({ codepoint: WindowsGlyph.LRSwitch, iconSize: 22, color: themeTokens(this.dark).accent,
          regular: this.regular, useIconFont: this.useIconFont })
      }.rotate({ angle: vertical ? 90 : 0 })
    }.constraintSize({ minWidth: 44 }).height(44).margin({ right: 3 }).padding(0)
      .borderRadius(8).backgroundColor(themeTokens(this.dark).accentSoft)
      .accessibilityText(t(vertical ? 'controls.selectionToolbar.flipVertical' : 'controls.selectionToolbar.flipHorizontal'))
      .bindTips(t(vertical ? 'controls.selectionToolbar.flipVertical' : 'controls.selectionToolbar.flipHorizontal'))
      .onClick(() => this.activate(vertical ? 'selectionFlipY' : 'selectionFlipX'))
  }

  @Builder
  private TransformActions() {
    Scroll() {
      Row() {
        if (this.advancedTransforms) {
          this.Item('advancedRotate', t('controls.selectionToolbar.advancedRotate'), WindowsGlyph.GestureRotate)
          this.Item('advancedSymmetry', t('controls.selectionToolbar.symmetry'), WindowsGlyph.LRSwitch)
        }
        this.TransformButton('selectionRotate:-90', '\u221290°', this.rotationLabel(-90))
        this.TransformButton('selectionRotate:90', '+90°', this.rotationLabel(90))
        this.TransformButton('selectionShrink', '80%', t('controls.selectionToolbar.shrink') + ' 80%')
        this.TransformButton('selectionEnlarge', '125%', t('controls.selectionToolbar.enlarge') + ' 125%')
        this.FlipButton(false)
        this.FlipButton(true)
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
        ToolbarGlyph({ codepoint: WindowsGlyph.Assistant, iconSize: 20, color: themeTokens(this.dark).accent,
          regular: this.regular, useIconFont: this.useIconFont })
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
      if (!this.hasSelection) {
        this.MultiSelectButton()
      } else if (this.group.length) {
        this.Item('', t('dialogs.common.back'), WindowsGlyph.Back)
        if (this.group === 'colors' && this.hasInk) {
          this.Palette()
        } else if (this.group === 'style' && this.hasInk) {
          this.Style()
        } else if (this.group === 'layers') {
          this.Layers()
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
        this.MultiSelectButton()
        if (this.hasInk && this.actions().style) this.Item('style', t('controls.selectionToolbar.style'), WindowsGlyph.Color)
        if (this.actions().transform) this.Item('transform', t('controls.selectionToolbar.transform'), WindowsGlyph.GestureRotate)
        if (this.actions().layers) this.Item('layers', t('controls.selectionToolbar.layers'), WindowsGlyph.MapLayers)
        if (this.actions().clone) {
          this.CloneButton()
        }
        if (this.actions().remove) {
          this.DeleteButton()
        }
        this.Item('more', t('modules.library.inspector.more'), WindowsGlyph.Tools)
      }
      if (this.hasSelection && !this.group.length && this.actions().close) {
        this.Item('clear', t('controls.selectionToolbar.cancel'), WindowsGlyph.Close)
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
