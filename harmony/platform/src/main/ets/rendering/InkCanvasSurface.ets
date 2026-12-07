// 下层保留已提交墨迹，上层绘制活动笔画和选区。
import { CanvasInkRenderer } from './CanvasInkRenderer';

@Component
export struct InkCanvasSurface {
  private committedSettings: RenderingContextSettings = new RenderingContextSettings(true);
  private activeSettings: RenderingContextSettings = new RenderingContextSettings(true);
  private committedContext: CanvasRenderingContext2D = new CanvasRenderingContext2D(this.committedSettings);
  private activeContext: CanvasRenderingContext2D = new CanvasRenderingContext2D(this.activeSettings);
  private committedReady: boolean = false;
  private activeReady: boolean = false;
  private renderer: CanvasInkRenderer | null = null;
  onRendererReady: (renderer: CanvasInkRenderer) => void = (renderer: CanvasInkRenderer) => {
    void renderer;
  };

  build() {
    Stack() {
      Canvas(this.committedContext)
        .width('100%')
        .height('100%')
        .onReady(() => {
          this.committedReady = true;
          this.checkReady();
        })
      Canvas(this.activeContext)
        .width('100%')
        .height('100%')
        .onReady(() => {
          this.activeReady = true;
          this.checkReady();
        })
    }
    .width('100%')
    .height('100%')
  }

  private checkReady(): void {
    if (!this.committedReady || !this.activeReady) return;
    if (this.renderer === null) this.renderer = new CanvasInkRenderer(this.committedContext, this.activeContext);
    this.renderer.invalidateSurface();
    this.onRendererReady(this.renderer);
  }
}
