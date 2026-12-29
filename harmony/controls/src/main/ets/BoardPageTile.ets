import { themeTokens } from './ThemeTokens';
import type { BoardPreview, PreviewItem } from './BoardPreview';

@Component
export struct BoardPageTile {
  @Prop dark: boolean = false;
  @Prop active: boolean = false;
  @Prop sample: boolean = false;
  @Prop previewWidth: number = 128;
  @Prop previewHeight: number = 84;
  model: BoardPreview = { name: '', paper: '#FFFFFFFF', paths: [], items: [] };
  onPick: () => void = () => {};
  private ink: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private grid: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));

  private drawPaper(): void {
    const w = this.previewWidth;
    const h = this.previewHeight;
    this.grid.clearRect(0, 0, w, h);
    this.grid.save();
    const box = this.model.paperBox;
    if (box !== undefined) {
      this.grid.beginPath();
      this.grid.rect(box[0], box[1], box[2] - box[0], box[3] - box[1]);
      this.grid.clip();
    }
    this.grid.fillStyle = this.model.pattern === 'Dotted' ? '#FF87A7C6' : '#FFCEDAE6';
    for (let y = h / 2 % 10; y < h; y += 10) {
      if (this.model.pattern === 'Dotted') {
        for (let x = w / 2 % 10; x < w; x += 10) this.grid.fillRect(x - 1, y - 1, 2, 2);
      } else this.grid.fillRect(0, y, w, 1);
    }
    if (this.model.pattern === 'Grid' || this.model.pattern === 'Coordinate') {
      for (let x = w / 2 % 10; x < w; x += 10) this.grid.fillRect(x, 0, 1, h);
    }
    if (this.model.pattern === 'Coordinate') {
      this.grid.fillStyle = '#FF52677E';
      this.grid.fillRect(0, h / 2, w, 1.5);
      this.grid.fillRect(w / 2, 0, 1.5, h);
    }
    this.grid.restore();
  }

  private draw(): void {
    this.ink.clearRect(0, 0, this.previewWidth, this.previewHeight);
    this.ink.lineJoin = 'round';
    this.ink.lineCap = 'round';
    for (const path of this.model.paths) {
      const points = path.points;
      this.ink.strokeStyle = path.color;
      this.ink.fillStyle = path.color;
      this.ink.lineWidth = path.width;
      if (points.length === 2) {
        this.ink.fillRect(points[0] - 1, points[1] - 1, 2, 2);
      } else {
        this.ink.beginPath();
        this.ink.moveTo(points[0], points[1]);
        for (let index = 2; index < points.length; index += 2) this.ink.lineTo(points[index], points[index + 1]);
        this.ink.stroke();
      }
    }
  }

  build() {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 5 }) {
        Stack({ alignContent: Alignment.TopStart }) {
          if (this.model.paperBox !== undefined) {
            Row() {}
              .width(this.model.paperBox[2] - this.model.paperBox[0])
              .height(this.model.paperBox[3] - this.model.paperBox[1])
              .position({ x: this.model.paperBox[0], y: this.model.paperBox[1] })
              .backgroundColor(this.model.paper).border({ width: 1, color: themeTokens(this.dark).stroke })
          }
          if (this.model.pattern === 'Grid' || this.model.pattern === 'Coordinate' ||
            this.model.pattern === 'Lined' || this.model.pattern === 'Dotted') {
            Canvas(this.grid).width(this.previewWidth).height(this.previewHeight).onReady(() => this.drawPaper())
              .hitTestBehavior(HitTestMode.None)
          }
          ForEach(this.model.items, (item: PreviewItem) => {
            if (item.source.length > 0) {
              Image(item.source).objectFit(ImageFit.Contain)
                .sourceSize({ width: this.previewWidth * 2, height: this.previewHeight * 2 })
                .width(item.box[2] - item.box[0]).height(item.box[3] - item.box[1])
                .position({ x: item.box[0], y: item.box[1] })
            } else {
              Text(item.label).fontSize(8).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
                .fontColor('#FF24415E').backgroundColor('#FFD1E3F3').borderRadius(2)
                .width(Math.max(4, item.box[2] - item.box[0])).height(Math.max(6, item.box[3] - item.box[1]))
                .position({ x: item.box[0], y: item.box[1] })
            }
          }, (_item: PreviewItem, index: number) => index.toString())
          if (!this.sample) {
            Canvas(this.ink).width(this.previewWidth).height(this.previewHeight).onReady(() => this.draw())
              .hitTestBehavior(HitTestMode.None)
          }
        }.width(this.previewWidth).height(this.previewHeight).clip(true).borderRadius(5)
        .backgroundColor(this.model.paperBox === undefined ? this.model.paper : themeTokens(this.dark).surfaceAlt)
        .hitTestBehavior(HitTestMode.None)
        Text(this.model.name).fontSize(13).fontWeight(this.active ? FontWeight.Medium : FontWeight.Regular)
          .width('100%').height(this.sample ? 32 : 20).wordBreak(WordBreak.NORMAL)
          .minFontSize(this.sample ? 10 : 12).maxFontSize(13)
          .maxLines(this.sample ? 2 : 1).textAlign(TextAlign.Center).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(this.active ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
      }.width(this.previewWidth).hitTestBehavior(HitTestMode.None)
    }.padding(6).width(this.previewWidth + 16).height(this.previewHeight + (this.sample ? 52 : 42))
    .border({ width: this.active ? 2 : 1, radius: 9,
      color: this.active ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
    .backgroundColor(this.active ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
    .accessibilityText(this.model.name).accessibilitySelected(this.active).onClick(() => this.onPick())
  }
}
