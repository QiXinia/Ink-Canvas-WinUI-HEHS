import { t } from '@inkcanvas/core';
import { AdvancedSelectionMode, AdvancedSelectionState } from '@inkcanvas/ink';
import { ToolbarGlyph, panelBackground, themeTokens, WindowsGlyph } from '@inkcanvas/controls';

@Component
export struct AdvancedSelectionPanel {
  @Prop dark: boolean = false;
  @Prop widthVp: number = 360;
  @Prop shortWindow: boolean = false;
  @Prop canApply: boolean = false;
  @Prop @Watch('syncAngle') state: AdvancedSelectionState | null = null;
  @State private angleInput: string = '0';
  onMode: (mode: AdvancedSelectionMode) => void = () => {};
  onAngle: (angle: number) => void = () => {};
  onCenter: () => void = () => {};
  onApply: () => void = () => {};
  onBack: () => void = () => {};

  aboutToAppear(): void { this.syncAngle(); }

  private syncAngle(): void {
    const angle = this.state?.Angle ?? 0;
    if (Number(this.angleInput) !== angle) this.angleInput = Math.round(angle).toString();
  }

  private title(): string {
    return t(this.state?.Mode === AdvancedSelectionMode.Rotate ? 'controls.selectionToolbar.advancedRotate' :
      'controls.selectionToolbar.symmetry');
  }

  private hint(): string {
    const state = this.state;
    if (state?.Mode === AdvancedSelectionMode.Rotate) {
      return t(state.First === null ? 'controls.selectionToolbar.rotateHintIdle' : 'controls.selectionToolbar.rotateHintActive');
    }
    if (state?.Mode === AdvancedSelectionMode.PointReflection) {
      return t(state.First === null ? 'controls.selectionToolbar.pointHintIdle' : 'controls.selectionToolbar.pointHintActive');
    }
    return t(state?.IsReady ? 'controls.selectionToolbar.axisHintReady' : state?.First != null ?
      'controls.selectionToolbar.axisHintFirst' : 'controls.selectionToolbar.axisHintIdle');
  }

  @Builder
  private Command(label: string, glyph: number, run: () => void, enabled: () => boolean = () => true, primary: boolean = false) {
    Button({ type: ButtonType.Normal }) {
      ToolbarGlyph({ codepoint: glyph, iconSize: 20,
        color: primary ? Color.White : themeTokens(this.dark).textPrimary })
    }.width(44).height(44).padding(0).borderRadius(7)
      .backgroundColor(primary ? '#FF0067C0' : Color.Transparent)
      .enabled(enabled()).opacity(enabled() ? 1 : 0.38).accessibilityText(label).bindTips(label).onClick(run)
  }

  @Builder
  private ReflectionChoice(mode: AdvancedSelectionMode, label: string) {
    Button({ type: ButtonType.Normal }) {
      Text(label).maxFontScale(1.25).fontSize(13).maxLines(2).textAlign(TextAlign.Center)
        .fontColor(themeTokens(this.dark).textPrimary)
    }.layoutWeight(1).height(45).padding({ left: 6, right: 6 }).borderRadius(7)
      .backgroundColor(this.state?.Mode === mode ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
      .accessibilitySelected(this.state?.Mode === mode).onClick(() => this.onMode(mode))
  }

  @Builder
  private Angle() {
    Row({ space: 4 }) {
      Slider({ value: this.state?.Angle ?? 0, min: -180, max: 180, step: 1 })
        .layoutWeight(1).height(44).selectedColor(themeTokens(this.dark).accent)
        .accessibilityText(t('controls.selectionToolbar.rotationAngle')).onChange((angle: number) => this.onAngle(angle))
      TextInput({ text: this.angleInput, placeholder: '0' }).height(44).width(59)
        .fontSize(15).maxLength(4).direction(Direction.Ltr).textAlign(TextAlign.Center)
        .accessibilityText(t('controls.selectionToolbar.rotationAngle'))
        .onChange((value: string) => {
          this.angleInput = value;
          const numeric = value.replace('−', '-').trim();
          if (/^-?\d{1,3}$/.test(numeric) && Math.abs(Number(numeric)) <= 180) this.onAngle(Number(numeric));
        }).onBlur(() => { this.angleInput = Math.round(this.state?.Angle ?? 0).toString(); })
      Text('°').fontSize(15).fontColor(themeTokens(this.dark).textSecondary)
    }.width('100%')
  }

  build() {
    Column({ space: this.shortWindow ? 2 : 5 }) {
      Row({ space: 3 }) {
        this.Command(t('dialogs.common.back'), WindowsGlyph.Back, this.onBack)
        Text(this.title()).fontSize(15).fontWeight(FontWeight.Medium).maxLines(2)
          .fontColor(themeTokens(this.dark).textPrimary).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        if (this.state?.Mode === AdvancedSelectionMode.Rotate) {
          this.Command(t('controls.selectionToolbar.selectionCenter'), WindowsGlyph.SelectWpf, this.onCenter)
        }
        this.Command(t('controls.selectionToolbar.apply'), WindowsGlyph.CheckMark, this.onApply, () => this.canApply, true)
      }.width('100%')
      if (this.state?.Mode === AdvancedSelectionMode.Rotate) {
        this.Angle()
      } else {
        Row({ space: 5 }) {
          this.ReflectionChoice(AdvancedSelectionMode.PointReflection, t('controls.selectionToolbar.pointSymmetry'))
          this.ReflectionChoice(AdvancedSelectionMode.AxisReflection, t('controls.selectionToolbar.axisSymmetry'))
        }.width('100%')
      }
      Text(this.hint()).fontSize(12).fontColor(themeTokens(this.dark).textSecondary)
        .maxLines(this.shortWindow ? 1 : 2).textOverflow({ overflow: TextOverflow.Ellipsis }).width('100%')
    }.width(this.widthVp).padding(7).borderRadius(12).backgroundColor(panelBackground(this.dark, false))
      .border({ width: 1, color: themeTokens(this.dark).stroke })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
