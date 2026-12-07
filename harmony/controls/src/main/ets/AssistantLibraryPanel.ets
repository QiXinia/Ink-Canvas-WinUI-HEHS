import { panelBackground } from './PanelStyle';

@Component
export struct AssistantLibraryPanel {
  @Prop dark: boolean = false;
  @Prop models: string[] = [];
  @Prop active: number = 0;
  @Prop attachments: string[] = [];
  @Prop sessions: string[] = [];
  @Prop busy: boolean = false;
  onClose: () => void = () => {};
  onSelectModel: (index: number) => void = () => {};
  onSaveModel: (name: string, endpoint: string, model: string) => boolean = () => false;
  onDeleteModel: (index: number) => void = () => {};
  onAddAttachment: () => void = () => {};
  onRemoveAttachment: (index: number) => void = () => {};
  onRestore: (index: number) => void = () => {};
  onDeleteSession: (index: number) => void = () => {};
  @State private name: string = '';
  @State private endpoint: string = '';
  @State private model: string = '';

  build() {
    Scroll() {
      Column({ space: 12 }) {
        Row() {
          Text('AI 助教工作区').fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
          Blank()
          Button('关闭').onClick(() => this.onClose())
        }.width('100%')
        Text('模型').fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        Row({ space: 8 }) {
          Select(this.models.map((name: string): SelectOption => ({ value: name })))
            .selected(this.active).value(this.models[this.active] ?? '环境默认')
            .onSelect((index: number) => this.onSelectModel(index)).layoutWeight(1)
          Button('移除').enabled(this.active > 0).onClick(() => this.onDeleteModel(this.active))
        }.width('100%')
        TextInput({ text: this.name, placeholder: '模型名称' }).onChange((text: string) => { this.name = text; })
        TextInput({ text: this.endpoint, placeholder: 'HTTPS 助教网关地址' })
          .onChange((text: string) => { this.endpoint = text; })
        TextInput({ text: this.model, placeholder: '模型 ID' }).onChange((text: string) => { this.model = text; })
        Button('保存模型').onClick(() => {
          if (this.onSaveModel(this.name, this.endpoint, this.model)) {
            this.name = '';
            this.endpoint = '';
            this.model = '';
          }
        })
        Text('附件').fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        ForEach(this.attachments, (name: string, index: number) => {
          Row({ space: 8 }) {
            Text(name).fontSize(14).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
            Button('移除').onClick(() => this.onRemoveAttachment(index))
          }.width('100%')
        }, (name: string, index: number) => index + ':' + name)
        Button('添加文本附件').enabled(!this.busy).onClick(() => this.onAddAttachment())
        if (this.sessions.length > 0) {
          Text('会话归档').fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
          ForEach(this.sessions, (title: string, index: number) => {
            Row({ space: 8 }) {
              Button(title).layoutWeight(1).onClick(() => this.onRestore(index))
              Button('删除').onClick(() => this.onDeleteSession(index))
            }.width('100%')
          }, (title: string, index: number) => index + ':' + title)
        }
      }.padding(18).width('100%').alignItems(HorizontalAlign.Start)
    }
    .width('92%').constraintSize({ maxWidth: 560, maxHeight: '85%' })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
