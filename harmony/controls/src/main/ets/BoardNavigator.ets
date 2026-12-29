import { t } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';
import { INK_ICON_REGULAR, ToolbarGlyph } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';

export interface BoardNavigatorModel {
  bounds: number[];
  viewport: number[];
  items: number[][];
  strokes: number[][];
  zoom: number;
}

@Component
export struct BoardNavigator {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop @Watch('draw') dark: boolean = false;
  @Prop @Watch('draw') mapWidth: number = 268;
  @Prop @Watch('draw') mapHeight: number = 156;
  @Prop @Watch('draw') model: BoardNavigatorModel = {
    bounds: [0, 0, 1, 1], viewport: [], items: [], strokes: [], zoom: 1
  };
  onNavigate: (x: number, y: number) => void = () => {};
  onZoom: (factor: number) => void = (factor: number) => { void factor; };
  onFitContent: () => void = () => {};
  onResetView: () => void = () => {};
  onClose: () => void = () => {};
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private touchDragging: boolean = false;
  private touchPointerId: number = -1;
  private mouseDragging: boolean = false;

  private projection(): number[] {
    const bounds = this.model.bounds;
    const worldWidth = Math.max(1, bounds[2] - bounds[0]);
    const worldHeight = Math.max(1, bounds[3] - bounds[1]);
    const scale = Math.max(0.0001,
      Math.min((this.mapWidth - 12) / worldWidth, (this.mapHeight - 12) / worldHeight));
    return [
      scale,
      (this.mapWidth - worldWidth * scale) / 2,
      (this.mapHeight - worldHeight * scale) / 2
    ];
  }

  private mapX(x: number, projection: number[], bounds: number[]): number {
    return projection[1] + (x - bounds[0]) * projection[0];
  }

  private mapY(y: number, projection: number[], bounds: number[]): number {
    return projection[2] + (y - bounds[1]) * projection[0];
  }

  private draw(): void {
    const canvas = this.context;
    const bounds = this.model.bounds;
    const projection = this.projection();
    canvas.clearRect(0, 0, this.mapWidth, this.mapHeight);

    canvas.strokeStyle = this.dark ? '#A8C9E8' : '#58718D';
    canvas.fillStyle = this.dark ? '#D6E4FA' : '#354F71';
    canvas.lineWidth = 1;
    for (const stroke of this.model.strokes) {
      if (stroke.length === 2) {
        canvas.fillRect(this.mapX(stroke[0], projection, bounds) - 1,
          this.mapY(stroke[1], projection, bounds) - 1, 2, 2);
        continue;
      }
      if (stroke.length < 4) continue;
      canvas.beginPath();
      canvas.moveTo(this.mapX(stroke[0], projection, bounds), this.mapY(stroke[1], projection, bounds));
      for (let i = 2; i + 1 < stroke.length; i += 2) {
        canvas.lineTo(this.mapX(stroke[i], projection, bounds), this.mapY(stroke[i + 1], projection, bounds));
      }
      canvas.stroke();
    }

    canvas.fillStyle = this.dark ? '#D6E4FA' : '#354F71';
    for (const item of this.model.items) {
      canvas.fillRect(
        this.mapX(item[0], projection, bounds),
        this.mapY(item[1], projection, bounds),
        Math.max(1, (item[2] - item[0]) * projection[0]),
        Math.max(1, (item[3] - item[1]) * projection[0])
      );
    }

    const view = this.model.viewport;
    if (view.length !== 8) return;
    canvas.beginPath();
    canvas.moveTo(this.mapX(view[0], projection, bounds), this.mapY(view[1], projection, bounds));
    for (let i = 2; i < view.length; i += 2) {
      canvas.lineTo(this.mapX(view[i], projection, bounds), this.mapY(view[i + 1], projection, bounds));
    }
    canvas.closePath();
    canvas.fillStyle = this.dark ? 'rgba(102, 205, 255, 0.14)' : 'rgba(0, 103, 192, 0.12)';
    canvas.fill();
    canvas.strokeStyle = this.dark ? '#66CDFF' : '#0067C0';
    canvas.lineWidth = 2;
    canvas.stroke();
  }

  private navigateAt(x: number, y: number): void {
    const projection = this.projection();
    const scale = projection[0];
    if (scale <= 0) return;
    const mapX = Math.max(0, Math.min(this.mapWidth, x));
    const mapY = Math.max(0, Math.min(this.mapHeight, y));
    this.onNavigate(
      (mapX - projection[1]) / scale + this.model.bounds[0],
      (mapY - projection[2]) / scale + this.model.bounds[1]
    );
  }

  private handleTouch(event: TouchEvent): void {
    if (event.type === TouchType.Cancel) {
      this.touchDragging = false;
      this.touchPointerId = -1;
      return;
    }
    if (event.type === TouchType.Down) {
      if (this.touchDragging || event.changedTouches.length === 0) return;
      this.touchDragging = true;
      this.touchPointerId = event.changedTouches[0].id;
    }
    if (!this.touchDragging) return;
    let point: TouchObject | null = null;
    for (const changed of event.changedTouches) {
      if (changed.id === this.touchPointerId) {
        point = changed;
        break;
      }
    }
    if (point !== null) this.navigateAt(point.x, point.y);
    if (event.type === TouchType.Up && point !== null) {
      this.touchDragging = false;
      this.touchPointerId = -1;
    }
  }

  private handleMouse(event: MouseEvent): void {
    if (event.action === MouseAction.Press && event.button === MouseButton.Left) {
      this.mouseDragging = true;
      this.navigateAt(event.x, event.y);
    } else if (event.action === MouseAction.Move && this.mouseDragging) {
      this.navigateAt(event.x, event.y);
    } else if (event.action === MouseAction.Release && this.mouseDragging) {
      this.navigateAt(event.x, event.y);
      this.mouseDragging = false;
    }
  }

  build() {
    Column({ space: 4 }) {
      Row() {
        Text(t('app.menu.boardNavigator'))
          .fontSize(12)
          .fontColor(this.dark ? Color.White : Color.Black)
          .maxLines(1)
          .textOverflow({ overflow: TextOverflow.Ellipsis })
          .layoutWeight(1)
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.ZoomOut, symbol: 'minus', iconSize: 18,
            color: themeTokens(this.dark).textPrimary, useIconFont: this.useIconFont, regular: this.regularIcons })
        }.width(38).height(36).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t('modules.infinite.command.zoomOut'))
          .bindTips(t('modules.infinite.command.zoomOut'))
          .onClick(() => this.onZoom(0.8))
        Text(Math.round(this.model.zoom * 100) + '%')
          .fontSize(11)
          .fontColor(this.dark ? '#D6E4FA' : '#354F71')
          .width(42)
          .textAlign(TextAlign.Center)
          .maxLines(1)
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.ZoomIn, symbol: 'plus', iconSize: 18,
            color: themeTokens(this.dark).textPrimary, useIconFont: this.useIconFont, regular: this.regularIcons })
        }.width(38).height(36).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t('modules.infinite.command.zoomIn'))
          .bindTips(t('modules.infinite.command.zoomIn'))
          .onClick(() => this.onZoom(1.25))
        Button() {
          Text(t('modules.infinite.command.fitContent'))
            .fontSize(11)
            .maxLines(1)
            .textOverflow({ overflow: TextOverflow.Ellipsis })
        }
          .height(36)
          .padding({ left: 6, right: 6 })
          .onClick(() => this.onFitContent())
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.Close, symbol: 'xmark', iconSize: 18,
            color: themeTokens(this.dark).textPrimary, useIconFont: this.useIconFont, regular: this.regularIcons })
        }.width(36).height(36).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t('dialogs.common.close'))
          .bindTips(t('dialogs.common.close'))
          .onClick(() => this.onClose())
      }
      .width(this.mapWidth)

      Canvas(this.context)
        .width(this.mapWidth)
        .height(this.mapHeight)
        .accessibilityText(t('controls.minimap.name'))
        .onReady(() => this.draw())
        .onTouch((event: TouchEvent) => this.handleTouch(event))
        .onMouse((event: MouseEvent) => this.handleMouse(event))
        .onHover((hovered: boolean) => {
          if (!hovered) this.mouseDragging = false;
        })

      Button(t('controls.boardNavigator.resetView'))
        .height(36)
        .fontSize(11)
        .alignSelf(ItemAlign.End)
        .onClick(() => this.onResetView())
    }
    .width(this.mapWidth + 16)
    .padding(8)
    .borderRadius(10)
    .backgroundColor(panelBackground(this.dark, false))
    .border({ width: 1, color: this.dark ? '#30FFFFFF' : '#26000000' })
  }
}
