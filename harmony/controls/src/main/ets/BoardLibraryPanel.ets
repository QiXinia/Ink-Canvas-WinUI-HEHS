import { panelBackground } from './PanelStyle';

@Component
export struct BoardLibraryPanel {
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop busy: boolean = false;
  @Prop files: string[] = [];
  @Prop snapshots: string[] = [];
  onOpen: (name: string) => void = () => {};
  onRestore: (name: string) => void = () => {};
  onCheckpoint: () => void = () => {};
  onSave: (name: string) => void = () => {};
  onImport: () => void = () => {};
  onClose: () => void = () => {};
  @State title: string = '';
  @State search: string = '';
  @State history: boolean = false;

  build() {
    Column({ space: 12 }) {
      Row() {
        Text('文稿库').fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button('关闭').onClick(() => this.onClose())
      }.width('100%')
      Row({ space: 8 }) {
        Button('本机文稿').onClick(() => { this.history = false; })
          .backgroundColor(this.history ? '#58677B' : '#0067C0')
        Button('历史快照').onClick(() => { this.history = true; })
          .backgroundColor(this.history ? '#0067C0' : '#58677B')
      }.width('100%')
      if (!this.history) {
        TextInput({ text: this.search, placeholder: '搜索本机保存的白板' })
          .onChange((value: string) => { this.search = value; })
      }
      Scroll() {
        Column({ space: 6 }) {
          if (this.history) {
            ForEach(this.snapshots, (name: string) => {
              Button('恢复副本 · ' + new Date(Number(name.split('-')[0])).toLocaleString('zh-CN'))
                .width('100%').enabled(!this.busy).onClick(() => this.onRestore(name))
            }, (name: string) => name)
            if (this.snapshots.length === 0) {
              Text('暂无历史快照').fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
            }
          } else {
            ForEach(this.files.filter((name: string) => name.toLowerCase().includes(this.search.trim().toLowerCase())),
              (name: string) => {
                Button(name.slice(0, -6)).width('100%').enabled(!this.busy)
                  .onClick(() => this.onOpen(name))
              }, (name: string) => name)
            if (this.files.length === 0) {
              Text('暂无本机白板').fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
            }
          }
        }.width('100%')
      }.layoutWeight(1).width('100%')
      if (this.history) {
        Button('为当前白板创建快照').enabled(!this.busy).onClick(() => this.onCheckpoint())
      } else {
        TextInput({ text: this.title, placeholder: '白板名称' }).maxLength(48)
          .onChange((value: string) => { this.title = value; })
        Row({ space: 8 }) {
          Button('保存当前白板副本').enabled(!this.busy && this.title.trim().length > 0)
            .onClick(() => this.onSave(this.title))
          Button('从文件打开').enabled(!this.busy).onClick(() => this.onImport())
        }.width('100%')
      }
    }
    .padding(16).width('92%').height('78%').constraintSize({ maxWidth: this.desktop ? 600 : 420 })
    .backgroundColor(panelBackground(this.dark, false)).borderRadius(14)
  }
}
