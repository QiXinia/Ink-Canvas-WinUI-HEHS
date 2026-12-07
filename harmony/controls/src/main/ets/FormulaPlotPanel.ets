import { panelBackground } from './PanelStyle';

@Component
export struct FormulaPlotPanel {
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop error: string = '';
  onInsert: (kind: number, formula: string, second: string) => void = () => {};
  onClose: () => void = () => {};
  @State kind: number = 0;
  @State formula: string = 'y=x^2';
  @State second: string = '3*sin(t)';

  build() {
    Scroll() {
      Column({ space: 12 }) {
        Row() {
          Text('公式绘图').fontSize(20).fontWeight(FontWeight.Medium)
          Blank()
          Button('关闭').onClick(() => this.onClose())
        }.width('100%')
        Row({ space: 6 }) {
          ForEach(['直角坐标', '参数方程', '极坐标'], (name: string, index: number) => {
            Button(name)
              .backgroundColor(this.kind === index ? '#0067C0' : '#58677B')
              .onClick(() => {
                if (this.kind === index) return;
                this.kind = index;
                this.formula = index === 0 ? 'y=x^2' : (index === 1 ? '3*cos(t)' : 'r=2+cos(t)');
              })
          }, (name: string) => name)
        }.width('100%')
        TextInput({ text: this.formula, placeholder: this.kind === 1 ? 'x(t)' : '公式' })
          .onChange((value: string) => { this.formula = value; }).maxLength(2048)
        if (this.kind === 1) {
          TextInput({ text: this.second, placeholder: 'y(t)' })
            .onChange((value: string) => { this.second = value; }).maxLength(2048)
        }
        if (this.error.length > 0) {
          Text(this.error).fontSize(14).fontColor(this.dark ? '#FFABA0' : '#9B2119').width('100%')
        }
        Button('插入到画布').width('100%')
          .onClick(() => this.onInsert(this.kind, this.formula, this.second))
      }.padding(16).alignItems(HorizontalAlign.Start)
    }
    .width('92%')
    .constraintSize({ maxWidth: this.desktop ? 480 : 400, maxHeight: '84%' })
    .backgroundColor(panelBackground(this.dark, false))
    .borderRadius(14)
    
  }
}
