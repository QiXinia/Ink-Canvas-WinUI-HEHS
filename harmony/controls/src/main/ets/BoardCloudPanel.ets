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
        Text('云同步').fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button('关闭').onClick(() => this.onClose())
      }.width('100%')
      if (!this.connected) {
        TextInput({ text: this.address, placeholder: '学校云同步 HTTPS 地址' })
          .onChange((value: string) => { this.address = value; })
        TextInput({ text: this.email, placeholder: '账号邮箱' }).type(InputType.Email)
          .onChange((value: string) => { this.email = value; })
        TextInput({ text: this.password, placeholder: '密码' }).type(InputType.Password)
          .onChange((value: string) => { this.password = value; })
        Button('登录').enabled(!this.busy && this.address.length > 0 && this.email.length > 0 && this.password.length > 0)
          .onClick(() => {
            this.onLogin(this.address, this.email, this.password);
            this.password = '';
          })
      } else {
        Row({ space: 8 }) {
          TextInput({ text: this.name, placeholder: '白板名称' }).maxLength(48).layoutWeight(1)
            .onChange((value: string) => { this.name = value; })
          Button('上传当前白板').enabled(!this.busy && this.name.trim().length > 0)
            .onClick(() => this.onUpload(this.name))
        }.width('100%')
        Scroll() {
          Column({ space: 6 }) {
            ForEach(this.files, (name: string, index: number) => {
              Button('打开云端副本 · ' + name).width('100%').enabled(!this.busy)
                .onClick(() => this.onDownload(index))
            }, (name: string, index: number) => name + ':' + index)
          }.width('100%')
        }.layoutWeight(1).width('100%')
      }
      if (this.busy || this.status.length > 0) {
        Text(this.busy ? '正在处理…' : this.status).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
      }
    }.padding(16).width('92%').height(this.connected ? '76%' : 'auto')
    .constraintSize({ maxWidth: this.desktop ? 580 : 440 }).borderRadius(14)
    .backgroundColor(panelBackground(this.dark, false))
  }
}
