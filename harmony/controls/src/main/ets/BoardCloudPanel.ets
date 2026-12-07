import { t } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';

@Component
export struct BoardCloudPanel {
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop connected: boolean = false;
  @Prop busy: boolean = false;
  @Prop status: string = '';
  @Prop files: string[] = [];
  onLogin: (url: string, email: string, password: string) => void = () => {};
  onUpload: (name: string) => void = () => {};
  onDownload: (index: number) => void = () => {};
  onClose: () => void = () => {};
  @State address: string = '';
  @State email: string = '';
  @State password: string = '';
  @State name: string = '';

  build() {
    Column({ space: 10 }) {
      Row() {
        Text(t('app.module.cloudSync')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button(t('dialogs.common.close')).onClick(() => this.onClose())
      }.width('100%')
      if (!this.connected) {
        TextInput({ text: this.address, placeholder: t('controls.boardCloud.servicePlaceholder') })
          .onChange((value: string) => { this.address = value; })
        TextInput({ text: this.email, placeholder: t('controls.boardCloud.accountEmail') }).type(InputType.Email)
          .onChange((value: string) => { this.email = value; })
        TextInput({ text: this.password, placeholder: t('modules.other.cloudSync.view.password') }).type(InputType.Password)
          .onChange((value: string) => { this.password = value; })
        Button(t('controls.boardCloud.signIn')).enabled(!this.busy && this.address.length > 0 && this.email.length > 0 && this.password.length > 0)
          .onClick(() => {
            this.onLogin(this.address, this.email, this.password);
            this.password = '';
          })
      } else {
        Row({ space: 8 }) {
          TextInput({ text: this.name, placeholder: t('modules.library.window.boardName') }).maxLength(48).layoutWeight(1)
            .onChange((value: string) => { this.name = value; })
          Button(t('controls.boardCloud.uploadCurrent')).enabled(!this.busy && this.name.trim().length > 0)
            .onClick(() => this.onUpload(this.name))
        }.width('100%')
        Scroll() {
          Column({ space: 6 }) {
            ForEach(this.files, (name: string, index: number) => {
              Button(t('controls.boardCloud.openCopy', name)).width('100%').enabled(!this.busy)
                .onClick(() => this.onDownload(index))
            }, (name: string, index: number) => name + ':' + index)
          }.width('100%')
        }.layoutWeight(1).width('100%')
      }
      if (this.busy || this.status.length > 0) {
        Text(this.busy ? t('controls.boardCloud.processing') : this.status).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
      }
    }.padding(16).width('92%').height(this.connected ? '76%' : 'auto')
    .constraintSize({ maxWidth: this.desktop ? 580 : 440 }).borderRadius(14)
    .backgroundColor(panelBackground(this.dark, false))
  }
}
