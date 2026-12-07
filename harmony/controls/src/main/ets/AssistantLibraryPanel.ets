import { t } from '@inkcanvas/core';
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
          Text(t('app.menu.aiLibrary')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
          Blank()
          Button(t('dialogs.common.close')).onClick(() => this.onClose())
        }.width('100%')
        Text(t('modules.ai.connectionSettings.model')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        Row({ space: 8 }) {
          Select(this.models.map((name: string): SelectOption => ({ value: name })))
            .selected(this.active).value(this.models[this.active] ?? t('app.assistant.environmentDefault'))
            .onSelect((index: number) => this.onSelectModel(index)).layoutWeight(1)
          Button(t('controls.panel.remove')).enabled(this.active > 0).onClick(() => this.onDeleteModel(this.active))
        }.width('100%')
        TextInput({ text: this.name, placeholder: t('controls.assistantLibrary.modelName') }).onChange((text: string) => { this.name = text; })
        TextInput({ text: this.endpoint, placeholder: t('controls.assistantLibrary.endpointPlaceholder') })
          .onChange((text: string) => { this.endpoint = text; })
        TextInput({ text: this.model, placeholder: t('controls.assistantLibrary.modelId') }).onChange((text: string) => { this.model = text; })
        Button(t('controls.assistantLibrary.saveModel')).onClick(() => {
          if (this.onSaveModel(this.name, this.endpoint, this.model)) {
            this.name = '';
            this.endpoint = '';
            this.model = '';
          }
        })
        Text(t('controls.assistantLibrary.attachments')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        ForEach(this.attachments, (name: string, index: number) => {
          Row({ space: 8 }) {
            Text(name).fontSize(14).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
            Button(t('controls.panel.remove')).onClick(() => this.onRemoveAttachment(index))
          }.width('100%')
        }, (name: string, index: number) => index + ':' + name)
        Button(t('controls.assistantLibrary.addTextAttachment')).enabled(!this.busy).onClick(() => this.onAddAttachment())
        if (this.sessions.length > 0) {
          Text(t('controls.assistantLibrary.sessionArchive')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
          ForEach(this.sessions, (title: string, index: number) => {
            Row({ space: 8 }) {
              Button(title).layoutWeight(1).onClick(() => this.onRestore(index))
              Button(t('dialogs.common.delete')).onClick(() => this.onDeleteSession(index))
            }.width('100%')
          }, (title: string, index: number) => index + ':' + title)
        }
      }.padding(18).width('100%').alignItems(HorizontalAlign.Start)
    }
    .width('92%').constraintSize({ maxWidth: 560, maxHeight: '85%' })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
