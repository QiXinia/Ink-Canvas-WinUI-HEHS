import { panelBackground } from './PanelStyle';
import { image } from '@kit.ImageKit';

@Component
struct PdfThumbnail {
  @Prop page: number = 0;
  @Prop rotation: number = 0;
  load: (index: number) => Promise<image.PixelMap | null> = async () => null;
  @State bitmap: image.PixelMap | null = null;
  private generation: number = 0;

  private visible(ratio: number): void {
    if (ratio <= 0) {
      this.release();
      return;
    }
    if (this.bitmap !== null) return;
    const generation = ++this.generation;
    void this.load(this.page).then(bitmap => {
      if (generation === this.generation) this.bitmap = bitmap;
      else if (bitmap !== null) void bitmap.release();
    }).catch(() => {});
  }

  private release(): void {
    this.generation++;
    const bitmap = this.bitmap;
    this.bitmap = null;
    if (bitmap !== null) setTimeout(() => { void bitmap.release(); }, 100);
  }

  aboutToDisappear(): void { this.release(); }

  build() {
    Stack() {
      if (this.bitmap !== null) Image(this.bitmap).objectFit(ImageFit.Contain).width('85%').height('85%')
        .rotate({ angle: this.rotation })
      else Text((this.page + 1).toString()).fontColor('#626C79')
    }.width(52).height(68).backgroundColor('#FFF5F6FA').borderRadius(4)
      .onVisibleAreaChange([0, 0.1], (visible: boolean, ratio: number) => this.visible(visible ? ratio : 0))
  }
}

@Component
export struct PdfOrganizerPanel {
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop count: number = 0;
  @Prop busy: boolean = false;
  @Prop current: number = 0;
  onExport: (order: number[], rotations: number[]) => void = () => {};
  onNavigate: (index: number) => void = () => {};
  loadThumbnail: (index: number) => Promise<image.PixelMap | null> = async () => null;
  onClose: () => void = () => {};
  @State order: number[] = [];
  @State editing: boolean = false;
  @State rotations: number[] = [];

  aboutToAppear(): void {
    this.reset();
  }

  private reset(): void {
    const order: number[] = [];
    for (let index = 0; index < this.count; index++) order.push(index);
    this.order = order;
    this.rotations = order.map(() => 0);
  }

  private move(index: number, delta: number): void {
    const next = this.order.slice();
    const current = next[index];
    next[index] = next[index + delta];
    next[index + delta] = current;
    this.order = next;
  }

  private rotatePage(page: number): void {
    const rotation = this.rotations.slice();
    rotation[page] = ((rotation[page] ?? 0) + 90) % 360;
    this.rotations = rotation;
  }

  build() {
    Column({ space: 12 }) {
      Row() {
        Text('PDF 页面整理').fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button(this.editing ? '浏览' : '整理').enabled(!this.busy).onClick(() => { this.editing = !this.editing; })
        Button('关闭').onClick(() => this.onClose())
      }.width('100%')
      List({ space: 8 }) {
        ForEach(this.order, (page: number, index: number) => {
          ListItem() {
            Row({ space: 8 }) {
              Row({ space: 6 }) {
                PdfThumbnail({ page, rotation: this.rotations[page], load: this.loadThumbnail })
                Text('第 ' + (page + 1) + ' 页').fontColor(this.dark ? Color.White : Color.Black)
              }.layoutWeight(1).onClick(() => this.onNavigate(page))
              if (this.editing) {
                Button('上移').enabled(index > 0 && !this.busy).onClick(() => this.move(index, -1))
                Button('下移').enabled(index + 1 < this.order.length && !this.busy).onClick(() => this.move(index, 1))
                Button('旋转').enabled(!this.busy).onClick(() => this.rotatePage(page))
                Button('移除').enabled(this.order.length > 1 && !this.busy)
                  .onClick(() => { this.order = this.order.filter((item: number) => item !== page); })
              }
            }.width('100%').backgroundColor(page === this.current ? '#248093B5' : Color.Transparent)
          }
        }, (page: number, index: number) => page.toString() + ':' + index)
      }.layoutWeight(1).width('100%')
      if (this.editing) {
        Row({ space: 8 }) {
          Button('恢复原页序').enabled(!this.busy).onClick(() => this.reset())
          Button('另存 PDF 副本').enabled(!this.busy && this.order.length > 0)
            .onClick(() => this.onExport(this.order.slice(), this.rotations.slice()))
        }.width('100%')
      }
    }.padding(16).width('92%').height('78%').constraintSize({ maxWidth: this.desktop ? 580 : 440 })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
