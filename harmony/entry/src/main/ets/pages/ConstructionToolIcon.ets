interface ToolMark {
  lines: number[][];
  dots?: number[][];
  circle?: number[];
}

const MARKS: Map<string, ToolMark> = new Map<string, ToolMark>([
  ['moveSelect', { lines: [[5, 3, 19, 14, 12, 16, 10, 22, 5, 3], [12, 16, 18, 23]] }],
  ['point', { lines: [], dots: [[13, 13, 3.4]] }],
  ['segment', { lines: [[5, 19, 21, 6]], dots: [[5, 19, 2.4], [21, 6, 2.4]] }],
  ['line', { lines: [[2, 21, 24, 4]], dots: [[8, 16, 1.8], [18, 9, 1.8]] }],
  ['ray', { lines: [[4, 20, 23, 5], [16, 6, 23, 5, 21, 12]], dots: [[4, 20, 2.2]] }],
  ['vector', { lines: [[4, 20, 21, 6], [13, 7, 21, 6, 19, 14]] }],
  ['polygon', { lines: [[4, 21, 7, 7, 19, 5, 23, 19, 4, 21]], dots: [[4, 21, 1.8], [7, 7, 1.8], [19, 5, 1.8], [23, 19, 1.8]] }],
  ['midpoint', { lines: [[4, 13, 22, 13]], dots: [[4, 13, 1.8], [13, 13, 3.2], [22, 13, 1.8]] }],
  ['circle', { lines: [[13, 13, 20, 6]], dots: [[13, 13, 2]], circle: [13, 13, 10] }],
  ['threePointCircle', { lines: [], dots: [[13, 3, 2], [4, 17, 2], [22, 17, 2]], circle: [13, 13, 10] }],
  ['intersect', { lines: [[3, 4, 23, 22], [3, 22, 23, 4]], dots: [[13, 13, 3.2]] }],
  ['perpendicularBisector', { lines: [[3, 13, 23, 13], [13, 3, 13, 23], [13, 17, 17, 17, 17, 13]],
    dots: [[3, 13, 1.6], [23, 13, 1.6]] }],
  ['parallel', { lines: [[3, 16, 18, 3], [8, 23, 23, 10]] }],
  ['perpendicular', { lines: [[3, 18, 23, 18], [13, 4, 13, 22], [13, 13, 18, 13, 18, 18]] }],
  ['angleBisector', { lines: [[4, 21, 4, 5], [4, 21, 22, 21], [4, 21, 19, 6]], dots: [[4, 21, 2]] }],
  ['closestPoint', { lines: [[3, 19, 23, 19], [13, 6, 13, 19]], dots: [[13, 6, 2.4], [13, 19, 2.4]] }]
]);

@Component
export struct ConstructionToolIcon {
  @Prop tool: string = 'moveSelect';
  @Prop @Watch('draw') foreground: string = '#172A40';
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private draw(): void {
    if (!this.ready) return;
    const mark = MARKS.get(this.tool);
    if (mark === undefined) return;
    const canvas = this.context;
    canvas.clearRect(0, 0, 26, 26);
    canvas.strokeStyle = this.foreground;
    canvas.fillStyle = this.foreground;
    canvas.lineWidth = 1.7;
    canvas.lineCap = 'round';
    canvas.lineJoin = 'round';
    for (const path of mark.lines) {
      canvas.beginPath();
      canvas.moveTo(path[0], path[1]);
      for (let index = 2; index < path.length; index += 2) canvas.lineTo(path[index], path[index + 1]);
      canvas.stroke();
    }
    if (mark.circle !== undefined) {
      canvas.beginPath();
      canvas.arc(mark.circle[0], mark.circle[1], mark.circle[2], 0, 2 * Math.PI);
      canvas.stroke();
    }
    for (const point of mark.dots ?? []) {
      canvas.beginPath();
      canvas.arc(point[0], point[1], point[2], 0, 2 * Math.PI);
      canvas.fill();
    }
  }

  build() {
    Canvas(this.context).width(26).height(26).hitTestBehavior(HitTestMode.None)
      .onReady(() => { this.ready = true; this.draw(); })
  }
}
