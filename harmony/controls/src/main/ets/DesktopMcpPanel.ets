import { t } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';

@Component
export struct DesktopMcpPanel {
  @Prop dark: boolean = false;
  @Prop toolNames: string[] = [];
  @Prop toolDetail: string = '';
  @Prop selectedKind: string = '';
  @Prop selectedIndex: number = -1;
  @Prop templateUri: string = '';
  @Prop output: string = '';
  @Prop busy: boolean = false;
  @Prop connected: boolean = false;
  @Prop assistantEnabled: boolean = false;
  onConnect: (url: string, token: string) => void = () => {};
  onSelect: (index: number) => void = () => {};
  onInvoke: (argumentsJson: string) => void = () => {};
  onClose: () => void = () => {};
  onDisconnect: () => void = () => {};
  onAssistantToggle: (enabled: boolean) => void = () => {};
  @State url: string = '';
  @State token: string = '';
  @State argumentsJson: string = '{}';

  build() {
    Scroll() {
      Column({ space: 12 }) {
        Row() {
          Text(t('app.module.mcp')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
          Blank()
          Button(t('dialogs.common.close')).onClick(() => this.onClose())
        }.width('100%')
        TextInput({ text: this.url, placeholder: t('controls.desktopMcp.servicePlaceholder') })
          .onChange((value: string) => { this.url = value; })
        TextInput({ text: this.token, placeholder: t('controls.desktopMcp.tokenPlaceholder') }).type(InputType.Password)
          .onChange((value: string) => { this.token = value; })
        Button(this.busy ? t('controls.desktopMcp.processing') : t('controls.desktopMcp.connect')).enabled(!this.busy)
          .onClick(() => this.onConnect(this.url, this.token))
        if (this.connected) {
          Row({ space: 8 }) {
            Text(t('controls.desktopMcp.allowAssistant')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
            Toggle({ type: ToggleType.Switch, isOn: this.assistantEnabled })
              .onChange((enabled: boolean) => this.onAssistantToggle(enabled))
            Button(t('controls.desktopMcp.disconnect')).onClick(() => this.onDisconnect())
          }.width('100%')
        }
        if (this.toolNames.length > 0) {
          Select(this.toolNames.map((name: string): SelectOption => { return { value: name }; }))
            .value(this.toolNames[this.selectedIndex] ?? t('controls.desktopMcp.selectPlaceholder')).enabled(!this.busy)
            .onSelect((index: number) => { this.argumentsJson = ''; this.onSelect(index); })
          Text(this.toolDetail).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
          if (this.selectedKind === 'tools' || this.selectedKind === 'prompts') {
            TextArea({ text: this.argumentsJson, placeholder: t('controls.desktopMcp.argumentsPlaceholder') }).height(96)
              .onChange((value: string) => { this.argumentsJson = value; })
          } else if (this.selectedKind === 'resourceTemplates') {
            TextInput({ text: this.argumentsJson, placeholder: t('controls.desktopMcp.expandedUriPlaceholder', this.templateUri) })
              .onChange((value: string) => { this.argumentsJson = value; })
          }
          Button(this.selectedKind === 'resources' || this.selectedKind === 'resourceTemplates' ? t('controls.desktopMcp.readResource') :
            (this.selectedKind === 'prompts' ? t('controls.desktopMcp.getPrompt') : t('controls.desktopMcp.callTool')))
            .enabled(!this.busy && this.selectedKind.length > 0 &&
              (this.selectedKind !== 'resourceTemplates' || this.argumentsJson.trim().length > 0))
            .onClick(() => this.onInvoke(this.argumentsJson.trim() || '{}'))
        }
        if (this.output.length > 0) {
          Text(this.output).fontSize(13).fontColor(this.dark ? Color.White : Color.Black).copyOption(CopyOptions.LocalDevice)
        }
      }.padding(18).width('100%').alignItems(HorizontalAlign.Start)
    }
    .width('92%').constraintSize({ maxWidth: 560, maxHeight: '85%' })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
