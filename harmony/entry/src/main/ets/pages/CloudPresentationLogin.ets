import { t } from '@inkcanvas/core';
import { panelBackground } from '@inkcanvas/controls';

@Component
export struct CloudPresentationLogin {
  @Prop dark: boolean = false;
  @Prop busy: boolean = false;
  @Prop status: string = '';
  @Prop watching: boolean = false;
  @Prop screen: boolean = false;
  onStart: (endpoint: string, email: string, password: string) => void = () => {};
  onClose: () => void = () => {};
  @State private address: string = '';
  @State private email: string = '';
  @State private password: string = '';

  build() {
    Column({ space: 10 }) {
      Row({ space: 8 }) {
        Text(t('app.presentation.cloud')).fontSize(19).fontWeight(FontWeight.Medium)
          .fontColor(this.dark ? Color.White : '#172A40').layoutWeight(1)
        Button(t('dialogs.common.back')).constraintSize({ minHeight: 44 }).onClick(() => this.onClose())
      }.width('100%')
      Text(t(this.screen ? 'app.presentation.mobileCloudScreenHint' :
        this.watching ? 'app.presentation.cloudSessions' : 'app.presentation.cloudLabHint')).fontSize(14).width('100%')
        .fontColor(this.dark ? '#C4CCD9' : '#3F556F')
      TextInput({ text: this.address, placeholder: t('controls.boardCloud.servicePlaceholder') })
        .enabled(!this.busy).enableAutoFill(false).onChange((value: string) => { this.address = value; })
      TextInput({ text: this.email, placeholder: t('controls.boardCloud.accountEmail') }).type(InputType.Email)
        .enabled(!this.busy).enableAutoFill(false).onChange((value: string) => { this.email = value; })
      TextInput({ text: this.password, placeholder: t('modules.other.cloudSync.view.password') }).type(InputType.Password)
        .enabled(!this.busy).enableAutoFill(false).onChange((value: string) => { this.password = value; })
      Button(t(this.watching || this.screen ? 'controls.boardCloud.signIn' : 'app.presentation.start')).width('100%').height(46)
        .enabled(!this.busy && !!this.address.trim() && !!this.email.trim() && !!this.password)
        .onClick(() => {
          this.onStart(this.address, this.email, this.password);
          this.password = '';
        })
      if (this.busy || this.status) {
        Text(this.busy ? t('controls.boardCloud.processing') : this.status).fontSize(13)
          .fontColor(this.dark ? '#CBD5E1' : '#475569').width('100%')
      }
    }.width('92%').constraintSize({ maxWidth: 480 }).padding(14).borderRadius(14)
      .backgroundColor(panelBackground(this.dark, false))
  }
}
