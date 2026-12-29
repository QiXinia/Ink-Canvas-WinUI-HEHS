// @parity src/InkCanvas.Controls/Controls/FloatingBar.cs
// 四卡布局：拖动把手 / 主栏 / 手势 / PPT 退出牌。平板与 2in1 使用同一组件。
import { t } from '@inkcanvas/core';
import { FLOATING_BAR_BUTTONS, FloatingBarButton, isInkEditingCommand } from './FloatingBarCatalog';
import { ThemeTokens, themeTokens } from './ThemeTokens';
import { IconGlyph, ToolbarGlyph, INK_ICON_REGULAR, symbolForButton } from './IconGlyph';
import { barCollapseTransition } from './Motion';
import { WindowsGlyph } from './WindowsGlyphs';
import { ShapeSymbol } from './ShapePicker';
import { SelectionRegionIcon, selectionToolLabel } from './SelectionRegionIcon';

@Component
export struct FloatingBar {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop dark: boolean = false;
  @Prop showLabels: boolean = false;
  @Prop uiScale: number = 1;
  @Prop selectedId: string = 'pen';
  @Prop lassoSelection: boolean = false;
  @Prop allowInkCommands: boolean = true;
  @Prop canUndo: boolean = false;
  @Prop canRedo: boolean = false;
  @Prop canClear: boolean = false;
  @Prop folded: boolean = false;
  @Prop pptActive: boolean = false;
  // 能力门控由 entry 探测后传入（controls 不直接依赖 platform）。
  @Prop materialBlur: boolean = false;
  @Prop symbolIcons: boolean = true;
  // true = 优先用内置 Fluent System Icons 字体渲染（与 Windows 端一致）；
  // false = 回退系统 SymbolGlyph。
  @Prop useIconFont: boolean = false;
  @Prop reduceMotion: boolean = false;
  // 磨砂玻璃：0 = 不透明，100 = 高通透（模糊半径与底色 alpha 联动）。
  @Prop glassIntensity: number = 55;
  // 窗口变窄时只滚动主工具区，保留拖动柄和手势入口。
  @Prop availableWidth: number = 0;
  // appearance 设置接线（显隐/彩色/透明按钮）。
  @Prop showEraserButton: boolean = true;
  @Prop showHideControlButton: boolean = false;
  @Prop showLRSwitchButton: boolean = false;
  @Prop showExitButton: boolean = false;
  @Prop showFingerToggle: boolean = false;
  @Prop colorfulBackground: boolean = false;
  @Prop transparentButtons: boolean = true;
  @Prop shapeKind: number = -1;
  @Prop polygonCount: number = 5;
  @Prop shapeSticky: boolean = false;
  onOptions: (id: string) => void = () => {};
  onAction: (id: string) => void = (id: string) => {
    void id;
  };
  onDrag: (dx: number, dy: number) => void = (dx: number, dy: number) => {
    void dx;
    void dy;
  };
  onDragFinished: () => void = () => {
  };
  // 手势开始：宿主记录当前位移基准，后续 onDrag 用「基准 + 累计偏移」，
  // 避免第二次拖动时把累计位移当成本次偏移导致跳位。
  onBarDragStart: () => void = () => {
  };

  private tokens(): ThemeTokens {
    return themeTokens(this.dark);
  }

  // Windows 端工具栏视觉：深色胶囊底、白色图标、实心蓝选中。
  private winIcon(): string {
    return '#F2FFFFFF';
  }

  private winSelected(): string {
    return '#FF2D6B8A';
  }

  private winSurface(): string {
    return '#FF232327';
  }

  private winSurfaceAlt(): string {
    return '#FF2A2A2F';
  }

  private winBorder(): string {
    return '#26FFFFFF';
  }

  private selectedButton(): FloatingBarButton {
    return FLOATING_BAR_BUTTONS.find(button => button.Id === this.selectedId) ?? FLOATING_BAR_BUTTONS[1];
  }

  private buttonEnabled(button: FloatingBarButton): boolean {
    if (button.Id === 'lrSwitch') return this.showLRSwitchButton;
    if (button.Id === 'undo' && !this.canUndo) return false;
    if (button.Id === 'redo' && !this.canRedo) return false;
    if (button.Id === 'clear' && !this.canClear) return false;
    return button.DefaultEnabled && (this.allowInkCommands || !isInkEditingCommand(button.Id));
  }

  @Builder
  BarGlyph(button: FloatingBarButton) {
    Stack({ alignContent: Alignment.BottomEnd }) {
      if (button.Id === 'select' && this.selectedId === 'select' && this.lassoSelection) {
        SelectionRegionIcon({ color: this.winIcon(), iconSize: 24 * this.uiScale })
      } else if (button.Id === 'shapes' && this.shapeKind >= 0) {
        ShapeSymbol({ kind: this.shapeKind, sides: this.polygonCount, sticky: this.shapeSticky,
          ink: this.winIcon() })
      } else {
        ToolbarGlyph({ symbol: symbolForButton(button.Id, button.Glyph), codepoint: button.FluentCodepoint,
          iconSize: 22 * this.uiScale, color: this.winIcon(), regular: this.regularIcons, useIconFont: this.useIconFont })
      }
      if (this.useIconFont && (button.Id === 'eraserCircle' || button.Id === 'eraserStroke')) {
        Stack() {
          IconGlyph({ symbol: '', fallback: '', size: 11 * this.uiScale, color: this.winIcon(), enabled: false,
            fluentCodepoint: button.Id === 'eraserCircle' ? WindowsGlyph.EraserOverlayCircle : WindowsGlyph.EraserOverlayStroke,
            regular: this.regularIcons, useIconFont: true })
        }
        .offset({ x: 4 * this.uiScale, y: 2 * this.uiScale })
      }
      if (button.Id === 'select' && (this.selectedId !== 'select' || !this.lassoSelection)) {
        Stack() {
          ToolbarGlyph({ symbol: 'badge_dot', codepoint: WindowsGlyph.SelectOverlay, iconSize: 11 * this.uiScale,
            color: this.winIcon(), regular: this.regularIcons, useIconFont: this.useIconFont })
        }.offset({ x: 4 * this.uiScale, y: 2 * this.uiScale })
      }
    }
  }

  private buttonVisible(button: FloatingBarButton): boolean {
    if (!this.allowInkCommands && isInkEditingCommand(button.Id)) return false;
    if (button.Id === 'insertImage' || button.Id === 'insertVideo') return false;
    if (button.Id === 'eraserCircle' || button.Id === 'eraserStroke') {
      return this.showEraserButton;
    }
    if (button.Id === 'hideControl') {
      return this.showHideControlButton;
    }
    if (button.Id === 'lrSwitch') {
      return this.showLRSwitchButton;
    }
    // 主栏内的「手势」按钮与右侧独立手势卡（GestureCard）的图标、动作完全重复：
    // 精简为一个入口，保留右侧手势卡，主栏不再渲染该按钮（catalog 目录数据保持不变）。
    if (button.Id === 'gesture') {
      return false;
    }
    // 「清空并鼠标」与「清空」+「鼠标」组合重复，图标也无法直观表达，精简掉。
    if (button.Id === 'clearAndMouse') {
      return false;
    }
    return button.DefaultVisible;
  }

  // 彩色浮条：C# PopupBrushes.FloatBarColorful 渐变 #9580B0FF → #95C0FFC0，(0,0)→(1,1)。
  // 非彩色时用同色双 stop 渐变等效纯色，保持单一渲染路径。
  private barGradient(base: string): LinearGradientOptions {
    if (this.colorfulBackground) {
      return { angle: 135, colors: [['#9580B0FF', 0.0], ['#95C0FFC0', 1.0]] };
    }
    return { angle: 135, colors: [[base, 0.0], [base, 1.0]] };
  }

  private buttonBase(): ResourceColor {
    if (this.transparentButtons) {
      return Color.Transparent;
    }
    return '#1AFFFFFF';
  }

  private alphaHex(alpha: number): string {
    const value = Math.max(0, Math.min(255, Math.round(alpha)));
    const hex = value.toString(16).toUpperCase();
    return hex.length === 1 ? '0' + hex : hex;
  }

  // 通透度越高：深色底越透明、模糊越强（与 Windows 端深色胶囊一致）。
  private glassTint(): string {
    const intensity = Math.min(100, Math.max(0, this.glassIntensity));
    const alpha = 0.9 - intensity * 0.005;
    return '#' + this.alphaHex(alpha * 255) + '1A1A1E';
  }

  private glassRadius(): number {
    return 2 + Math.min(100, Math.max(0, this.glassIntensity)) * 0.32;
  }

  private barFill(): LinearGradientOptions {
    if (!this.materialBlur) {
      return this.barGradient(this.winSurface());
    }
    const tint = this.glassTint();
    return { angle: 135, colors: [[tint, 0.0], [tint, 1.0]] };
  }

  private primaryWidth(): number {
    const count = FLOATING_BAR_BUTTONS.filter(button => this.buttonVisible(button)).length +
      Number(this.showFingerToggle) + Number(this.showExitButton);
    return count * Math.max(44, this.tokens().buttonWidth * this.uiScale) + 12;
  }

  private primaryViewportWidth(): number {
    if (this.availableWidth <= 0) return this.primaryWidth();
    const padding = this.tokens().barPadding;
    const cards = 2 * Math.max(44, 44 * this.uiScale) +
      (this.pptActive ? Math.max(44, 41.667 * this.uiScale) : 0);
    const spacing = (this.pptActive ? 3 : 2) * 2.778 * this.uiScale;
    const available = this.availableWidth - cards - spacing - (padding[0] + padding[2]) * this.uiScale - 18;
    return Math.max(1, Math.min(this.primaryWidth(), available));
  }

  private expandedOverflow(): boolean {
    return this.primaryViewportWidth() < this.primaryWidth();
  }

  build() {
    Row({ space: 2.778 * this.uiScale }) {
      this.DragHandleCard()
      if (!this.folded) {
        if (this.expandedOverflow()) {
          Scroll() {
            this.PrimaryCard()
          }
          .width(this.primaryViewportWidth())
          .scrollable(ScrollDirection.Horizontal)
          .scrollBar(BarState.Auto)
          .align(Alignment.Start)
        } else {
          this.PrimaryCard()
        }
        this.GestureCard()
      } else {
        this.CollapsedCapsule()
      }
      if (this.pptActive) {
        this.PptExitCard()
      }
    }
    .padding({
      left: this.tokens().barPadding[0] * this.uiScale,
      top: this.tokens().barPadding[1] * this.uiScale,
      right: this.tokens().barPadding[2] * this.uiScale,
      bottom: this.tokens().barPadding[3] * this.uiScale
    })
    .linearGradient(this.barFill())
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
    .backgroundBlurStyle(BlurStyle.NONE)
    .borderRadius(16)
    .border({ width: 1, color: this.winBorder() })
    .gesture(
      PanGesture({ direction: !this.folded && this.expandedOverflow() ? PanDirection.Vertical : PanDirection.All })
        .onActionStart(() => {
          this.onBarDragStart();
        })
        .onActionUpdate((event: GestureEvent) => {
          this.onDrag(event.offsetX, event.offsetY);
        })
        .onActionEnd((event: GestureEvent) => {
          // 结束帧再同步一次最终偏移：部分输入/快速拖动最后一帧不触发
          // onActionUpdate，只用中间帧会让工具栏停在半途。
          this.onDrag(event.offsetX, event.offsetY);
          this.onDragFinished();
        })
    )
  }

  @Builder
  private HandleDots() {
    Row({ space: 4 * this.uiScale }) {
      Row().width(3 * this.uiScale).height(3 * this.uiScale).borderRadius(2 * this.uiScale)
        .backgroundColor('#99FFFFFF')
      Row().width(3 * this.uiScale).height(3 * this.uiScale).borderRadius(2 * this.uiScale)
        .backgroundColor('#99FFFFFF')
    }
  }

  @Builder
  DragHandleCard() {
    Column({ space: 4 * this.uiScale }) {
      this.HandleDots()
      this.HandleDots()
    }
    .width(Math.max(44, 44 * this.uiScale))
    .height(Math.max(44, 44 * this.uiScale))
    .justifyContent(FlexAlign.Center)
    .borderRadius(22)
    .linearGradient(this.barGradient(this.winSurfaceAlt()))
    .accessibilityText(t('floatingBar.dragHandle.tooltip')).bindTips(t('floatingBar.dragHandle.tooltip'))
    .onClick(() => {
      this.onAction('toggleCollapse');
    })
    .gesture(
      PanGesture({ direction: PanDirection.Horizontal })
        .onActionStart(() => this.onBarDragStart())
        .onActionUpdate((event: GestureEvent) => this.onDrag(event.offsetX, event.offsetY))
        .onActionEnd((event: GestureEvent) => {
          this.onDrag(event.offsetX, event.offsetY);
          this.onDragFinished();
        })
    )
  }

  // 折叠胶囊：当前工具 + 展开箭头；用 Button 承载点击（真机触摸下 onClick/gesture 易被父级手势拦截）。
  @Builder
  CollapsedCapsule() {
    Button({ type: ButtonType.Normal, stateEffect: false }) {
      Row({ space: 2 }) {
        Column() {
          this.BarGlyph(this.selectedButton())
        }
        .width(Math.max(44, 44 * this.uiScale))
        .height(Math.max(44, 44 * this.uiScale))
        .justifyContent(FlexAlign.Center)


        Column() {
          ToolbarGlyph({ codepoint: WindowsGlyph.ChevronDown, iconSize: 15 * this.uiScale, color: this.winIcon(),
            regular: this.regularIcons, useIconFont: this.useIconFont })
        }
        .width(Math.max(44, 34 * this.uiScale))
        .height(Math.max(44, 44 * this.uiScale))
        .justifyContent(FlexAlign.Center)
      }
      .backgroundColor(this.winSurface())
      .borderRadius(22)
    }
    .backgroundColor(Color.Transparent)
    .padding(0)
    .accessibilityText(t('floatingBar.handle.expand')).bindTips(t('floatingBar.handle.expand'))
    .onClick(() => {
      this.onAction('toggleCollapse');
    })
    .gesture(
      PanGesture()
        .onActionStart(() => {
          this.onBarDragStart();
        })
        .onActionUpdate((event: GestureEvent) => {
          this.onDrag(event.offsetX, event.offsetY);
        })
        .onActionEnd((event: GestureEvent) => {
          // 结束帧再同步一次最终偏移：部分输入/快速拖动最后一帧不触发
          // onActionUpdate，只用中间帧会让工具栏停在半途。
          this.onDrag(event.offsetX, event.offsetY);
          this.onDragFinished();
        })
    )
    .transition(barCollapseTransition(this.reduceMotion))
  }

  @Builder
  PrimaryCard() {
    Row({ space: 0 }) {
      ForEach(FLOATING_BAR_BUTTONS, (button: FloatingBarButton) => {
        if (this.buttonVisible(button)) {
          this.ButtonCell(button)
        }
      }, (button: FloatingBarButton) => button.Id)
      if (this.showFingerToggle) {
        this.ExtraCell('fingerMode', t('floatingBar.fingerMode.label'), 'person_2', '\uE716')
      }
      if (this.showExitButton) {
        this.ExtraCell('exit', t('floatingBar.more.exit'), 'xmark', '\uE711')
      }
    }
    .padding({ left: 6, right: 6, top: 2, bottom: 2 })
    .linearGradient(this.barGradient(this.winSurface()))
    .borderRadius(16)
    .transition(barCollapseTransition(this.reduceMotion))
  }

  // 目录外的条件按钮（退出/手指模式），不改 19 按钮目录（floating-bar-catalog 向量钉住）。
  @Builder
  ExtraCell(id: string, label: string, symbol: string, glyph: string) {
    Column() {
      IconGlyph({
        symbol: symbol,
        fallback: '',
        size: 22 * this.uiScale,
        color: this.winIcon(),
        enabled: this.symbolIcons,
        glyph: glyph,
        regular: this.regularIcons,
        useIconFont: this.useIconFont
      })
      if (this.showLabels) {
        Text(label)
          .fontSize(this.tokens().labelSize * this.uiScale)
          .fontColor(this.winIcon())
          .margin({ top: -1.389 * this.uiScale })
      }
    }
    .width(Math.max(44, this.tokens().buttonWidth * this.uiScale))
    .height(Math.max(44, this.tokens().buttonHeight * this.uiScale))
    .justifyContent(FlexAlign.Center)
    .borderRadius(this.selectedId === id ? 12 : 10)
    .backgroundColor(this.selectedId === id ? this.winSelected() : this.buttonBase())
    .accessibilityText(label).bindTips(label)
    .onClick(() => {
      this.onAction(id);
    })
  }

  @Builder
  ButtonCell(button: FloatingBarButton) {
    Column() {
      this.BarGlyph(button)
      if (this.showLabels) {
        Text(t(button.LabelKey))
          .fontSize(this.tokens().labelSize * this.uiScale)
          .fontColor(this.winIcon())
          .margin({ top: -1.389 * this.uiScale })
      }
    }
    .width(Math.max(44, this.tokens().buttonWidth * this.uiScale))
    .height(Math.max(44, this.tokens().buttonHeight * this.uiScale))
    .justifyContent(FlexAlign.Center)
    .borderRadius(this.selectedId === button.Id ? 12 : 10)
    .backgroundColor(this.selectedId === button.Id ? this.winSelected() : this.buttonBase())
    .enabled(this.buttonEnabled(button))
    .opacity(this.buttonEnabled(button) ? 1 : 0.4)
    .accessibilityText(selectionToolLabel(button.Id === 'select' && this.selectedId === 'select',
      this.lassoSelection, t(button.LabelKey)))
    .bindTips(selectionToolLabel(button.Id === 'select' && this.selectedId === 'select', this.lassoSelection, t(button.TooltipKey)))
    .id(button.Id === 'shapes' ? 'ink-shapes' : 'FloatingBar-' + button.Id)
    .accessibilitySelected(this.selectedId === button.Id)
    .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onOptions(button.Id)))
    .onClick(() => {
      if (this.buttonEnabled(button)) {
        this.onAction(button.Id);
      }
    })
  }

  @Builder
  GestureCard() {
    Column() {
      IconGlyph({
        symbol: 'hand_tap',
        fallback: '',
        size: 22 * this.uiScale,
        color: this.winIcon(),
        enabled: this.symbolIcons,
        fluentCodepoint: WindowsGlyph.Gesture,
        regular: this.regularIcons,
        useIconFont: this.useIconFont
      })
      if (this.showLabels) {
        Text(t('floatingBar.gesture.label'))
          .fontSize(this.tokens().labelSize * this.uiScale)
          .fontColor(this.winIcon())
      }
    }
    .width(Math.max(44, 44 * this.uiScale))
    .height(Math.max(44, 44 * this.uiScale))
    .justifyContent(FlexAlign.Center)
    .borderRadius(22)
    .linearGradient(this.barGradient(this.winSurfaceAlt()))
    .transition(barCollapseTransition(this.reduceMotion))
    .accessibilityText(t('floatingBar.gesture.label')).bindTips(t('floatingBar.gesture.tooltip'))
    .onClick(() => {
      this.onAction('gesture');
    })
  }

  @Builder
  PptExitCard() {
    Column() {
      Text(t('floatingBar.more.exit'))
        .fontSize(11 * this.uiScale)
        .fontColor(this.winIcon())
    }
    .width(Math.max(44, 41.667 * this.uiScale))
    .height(Math.max(44, 27.778 * this.uiScale))
    .justifyContent(FlexAlign.Center)
    .borderRadius(22)
    .linearGradient(this.barGradient(this.winSurfaceAlt()))
    .onClick(() => {
      this.onAction('pptExit');
    })
  }
}
