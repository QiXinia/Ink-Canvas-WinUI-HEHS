import { t, AssistantProtocol } from '@inkcanvas/core';
import type { AssistantModelProfile } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';

@Component
export struct AssistantLibraryPanel {
  @Prop dark: boolean = false;
  @Prop models: string[] = [];
  @Prop active: number = 0;
  @Prop attachments: string[] = [];
  @Prop attachmentImages: string[] = [];
  @Prop hasSelection: boolean = false;
  @Prop sessions: string[] = [];
  @Prop busy: boolean = false;
  onClose: () => void = () => {};
  onNewChat: () => void = () => {};
  onSelectModel: (index: number) => Promise<boolean> = async () => false;
  getProfile: (index: number) => AssistantModelProfile | undefined = () => undefined;
  onSaveModel: (profile: AssistantModelProfile, key: string, forget: boolean) => Promise<number> = async () => -1;
  onDeleteModel: (index: number) => Promise<boolean> = async () => false;
  onAddAttachment: () => void = () => {};
  onCaptureSelection: () => void = () => {};
  onPreviewAttachment: (index: number) => void = () => {};
  onRemoveAttachment: (index: number) => void = () => {};
  onRestore: (index: number) => void = () => {};
  onDeleteSession: (index: number) => void = () => {};
  @State private name: string = '';
  @State private endpoint: string = '';
  @State private model: string = '';
  @State private protocol: AssistantProtocol = AssistantProtocol.Gateway;
  @State private apiKey: string = '';
  @State private forget: boolean = false;
  @State private stored: boolean = false;
  @State private selected: number = 0;

  aboutToAppear(): void {
    this.loadModel(this.active);
  }

  private loadModel(index: number): void {
    this.selected = index;
    const profile = this.getProfile(index);
    this.name = profile?.name ?? '';
    this.endpoint = profile?.endpoint ?? '';
    this.model = profile?.model ?? '';
    this.protocol = profile?.protocol ?? AssistantProtocol.Gateway;
    this.stored = !!profile?.credentialId;
    this.apiKey = '';
    this.forget = false;
  }

  private async selectModel(index: number): Promise<void> {
    this.selected = index;
    if (await this.onSelectModel(index)) this.loadModel(index);
    else this.selected = this.active;
  }

  private async deleteModel(): Promise<void> {
    if (await this.onDeleteModel(this.active)) this.loadModel(0);
  }

  private protocols(): string[] {
    return [t('modules.ai.archive.protocolInkCanvas'), t('modules.ai.archive.protocolOpenAi'),
      'OpenAI Responses', 'Anthropic Messages', 'Google Gemini'];
  }

  private async saveModel(): Promise<void> {
    const profile: AssistantModelProfile = {
      name: this.name, endpoint: this.endpoint, model: this.model, protocol: this.protocol
    };
    const index = await this.onSaveModel(profile, this.apiKey, this.forget);
    this.apiKey = '';
    if (index > 0) this.loadModel(index);
  }

  build() {
    Scroll() {
      Column({ space: 12 }) {
        Row() {
          Text(t('app.menu.aiLibrary')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
            .maxLines(2).layoutWeight(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          Button(t('dialogs.common.close')).onClick(() => this.onClose())
        }.width('100%')
        Button(t('modules.ai.agent.newConversation')).width('100%').enabled(!this.busy)
          .onClick(() => this.onNewChat())
        if (this.hasSelection) {
          Button(t('controls.assistant.status.capturing')).width('100%').height(44)
            .enabled(!this.busy && this.attachments.length < 6).onClick(() => this.onCaptureSelection())
        }
        Text(t('controls.assistantLibrary.attachments')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        ForEach(this.attachments, (name: string, index: number) => {
          Row({ space: 8 }) {
            if (this.attachmentImages[index]) {
              Image('data:image/jpeg;base64,' + this.attachmentImages[index])
                .width(52).height(48).objectFit(ImageFit.Contain).borderRadius(6)
                .accessibilityText(name).onClick(() => this.onPreviewAttachment(index))
            }
            Text(name).fontSize(14).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
              .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
            Button(t('controls.panel.remove')).height(44).enabled(!this.busy).onClick(() => this.onRemoveAttachment(index))
          }.width('100%')
        }, (name: string, index: number) => index + ':' + name)
        Button(t('modules.ai.layout.addImageOrFile')).enabled(!this.busy && this.attachments.length < 6)
          .onClick(() => this.onAddAttachment())
        Text(t('modules.ai.connectionSettings.model')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
        Row({ space: 8 }) {
          Select(this.models.map((name: string): SelectOption => ({ value: name })))
            .selected(this.selected).value(this.models[this.selected] ?? t('app.assistant.environmentDefault'))
            .enabled(!this.busy).onSelect((index: number) => { void this.selectModel(index); }).layoutWeight(1)
          Button(t('controls.panel.remove')).enabled(this.active > 0 && !this.busy)
            .onClick(() => { void this.deleteModel(); })
        }.width('100%')
        TextInput({ text: this.name, placeholder: t('controls.assistantLibrary.modelName') }).enabled(!this.busy).maxLength(80)
          .onChange((text: string) => {
            this.name = text;
            this.stored = !!this.getProfile(this.active)?.credentialId && this.name.trim() === this.models[this.active];
            this.forget = false;
          })
        Text(t('modules.ai.archive.protocolLabel')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
        Select(this.protocols().map((name: string): SelectOption => ({ value: name })))
          .selected(this.protocol).value(this.protocols()[this.protocol]).width('100%').enabled(!this.busy)
          .onSelect((index: number) => { this.protocol = index as AssistantProtocol; })
        TextInput({ text: this.endpoint, placeholder: this.protocol === AssistantProtocol.Gateway ?
          t('controls.assistantLibrary.endpointPlaceholder') : 'https://…/v1' }).enabled(!this.busy).maxLength(1024)
          .onChange((text: string) => { this.endpoint = text; })
        TextInput({ text: this.model, placeholder: t('controls.assistantLibrary.modelId') }).enabled(!this.busy).maxLength(256).onChange((text: string) => { this.model = text; })
        Row({ space: 8 }) {
          TextInput({ text: this.apiKey, placeholder: t('modules.ai.archive.apiKeyLabel') + (this.stored && !this.forget ? ' ••••' : '') })
            .layoutWeight(1).enabled(!this.busy).type(InputType.Password).enableAutoFill(false).maxLength(1024)
            .onChange((text: string) => { this.apiKey = text; })
          if (this.stored && !this.apiKey) {
            Button(this.forget ? t('dialogs.common.cancel') : t('controls.panel.remove'))
              .enabled(!this.busy).onClick(() => { this.forget = !this.forget; })
          }
        }.width('100%')
        Button(t('controls.assistantLibrary.saveModel')).enabled(!this.busy)
          .onClick(() => { void this.saveModel(); })
        if (this.sessions.length > 0) {
          Text(t('controls.assistantLibrary.sessionArchive')).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
          ForEach(this.sessions, (title: string, index: number) => {
            Row({ space: 8 }) {
              Button(title).layoutWeight(1).enabled(!this.busy).onClick(() => this.onRestore(index))
              Button(t('dialogs.common.delete')).enabled(!this.busy).onClick(() => this.onDeleteSession(index))
            }.width('100%')
          }, (title: string, index: number) => index + ':' + title)
        }
      }.padding(18).width('100%').alignItems(HorizontalAlign.Start)
    }
    .width('92%').constraintSize({ maxWidth: 560, maxHeight: '85%' })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
