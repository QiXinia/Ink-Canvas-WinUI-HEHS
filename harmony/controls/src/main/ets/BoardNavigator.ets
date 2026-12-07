import { t } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';

export interface BoardNavigatorModel {
  bounds: number[];
  viewport: number[];
  items: number[][];
}

const MAP_WIDTH = 192;
const MAP_HEIGHT = 128;

@Component
export struct BoardNavigator {
  @Prop dark: boolean = false;
  @Prop @Watch('draw') model: BoardNavigatorModel = { bounds: [0, 0, 1, 1], viewport: [], items: [] };
  onNavigate: (x: number, y: number) => void = () => {};
  onResetView: () => void = () => {};
  onClose: () => void = () => {};
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));

  private projection(): number[] {
    const b = this.model.bounds;
    const scale = Math.min((MAP_WIDTH - 12) / Math.max(1, b[2] - b[0]), (MAP_HEIGHT - 12) / Math.max(1, b[3] - b[1]));
    return [scale, (MAP_WIDTH - (b[2] - b[0]) * scale) / 2, (MAP_HEIGHT - (b[3] - b[1]) * scale) / 2];
  }

  private draw(): void {
    const canvas = this.context;
    canvas.clearRect(0, 0, MAP_WIDTH, MAP_HEIGHT);
    const p = this.projection();
    const bounds = this.model.bounds;
    canvas.fillStyle = this.dark ? '#D6E4FA' : '#354F71';
    for (const item of this.model.items) {
      canvas.fillRect(p[1] + (item[0] - bounds[0]) * p[0], p[2] + (item[1] - bounds[1]) * p[0],
        Math.max(1, (item[2] - item[0]) * p[0]), Math.max(1, (item[3] - item[1]) * p[0]));
    }
    const view = this.model.viewport;
    if (view.length !== 8) return;
    canvas.strokeStyle = this.dark ? '#66CDFF' : '#0067C0';
    canvas.lineWidth = 1.5;
    canvas.beginPath();
    canvas.moveTo(p[1] + (view[0] - bounds[0]) * p[0], p[2] + (view[1] - bounds[1]) * p[0]);
    for (let i = 2; i < view.length; i += 2) {
      canvas.lineTo(p[1] + (view[i] - bounds[0]) * p[0], p[2] + (view[i + 1] - bounds[1]) * p[0]);
    }
    canvas.closePath();
    canvas.stroke();
  }

  build() {
    Column({ space: 4 }) {
      Row({ space: 8 }) {
        Text(t('app.menu.boardNavigator')).fontSize(12).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button(t('controls.boardNavigator.resetView')).fontSize(12).onClick(() => this.onResetView())
        Button(t('dialogs.common.close')).fontSize(12).onClick(() => this.onClose())
      }.width(MAP_WIDTH)
      Canvas(this.context).width(MAP_WIDTH).height(MAP_HEIGHT)
        .onReady(() => this.draw())
        .onTouch((event: TouchEvent) => {
          if (event.type !== TouchType.Up || event.changedTouches.length === 0) return;
          const point = event.changedTouches[0];
          const p = this.projection();
          this.onNavigate((point.x - p[1]) / p[0] + this.model.bounds[0],
            (point.y - p[2]) / p[0] + this.model.bounds[1]);
        })
    }.padding(8).borderRadius(10).backgroundColor(panelBackground(this.dark, false))
  }
}
