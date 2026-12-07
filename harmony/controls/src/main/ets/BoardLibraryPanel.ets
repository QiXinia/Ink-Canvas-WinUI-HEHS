import { currentLanguage, t } from '@inkcanvas/core';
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
        Text(t('modules.library.window.title')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
        Blank()
        Button(t('dialogs.common.close')).onClick(() => this.onClose())
      }.width('100%')
      Row({ space: 8 }) {
        Button(t('controls.boardLibrary.localBoards')).onClick(() => { this.history = false; })
          .backgroundColor(this.history ? '#58677B' : '#0067C0')
        Button(t('controls.boardLibrary.historySnapshots')).onClick(() => { this.history = true; })
          .backgroundColor(this.history ? '#0067C0' : '#58677B')
      }.width('100%')
      if (!this.history) {
        TextInput({ text: this.search, placeholder: t('controls.boardLibrary.searchPlaceholder') })
          .onChange((value: string) => { this.search = value; })
      }
      Scroll() {
        Column({ space: 6 }) {
          if (this.history) {
            ForEach(this.snapshots, (name: string) => {
              Button(t('controls.boardLibrary.restoreCopy', new Date(Number(name.split('-')[0])).toLocaleString(currentLanguage())))
                .width('100%').enabled(!this.busy).onClick(() => this.onRestore(name))
            }, (name: string) => name)
            if (this.snapshots.length === 0) {
              Text(t('controls.boardLibrary.noSnapshots')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
            }
          } else {
            ForEach(this.files.filter((name: string) => name.toLowerCase().includes(this.search.trim().toLowerCase())),
              (name: string) => {
                Button(name.slice(0, -6)).width('100%').enabled(!this.busy)
                  .onClick(() => this.onOpen(name))
              }, (name: string) => name)
            if (this.files.length === 0) {
              Text(t('controls.boardLibrary.noBoards')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
            }
          }
        }.width('100%')
      }.layoutWeight(1).width('100%')
      if (this.history) {
        Button(t('controls.boardLibrary.createSnapshot')).enabled(!this.busy).onClick(() => this.onCheckpoint())
      } else {
        TextInput({ text: this.title, placeholder: t('modules.library.window.boardName') }).maxLength(48)
          .onChange((value: string) => { this.title = value; })
        Row({ space: 8 }) {
          Button(t('controls.boardLibrary.saveCopy')).enabled(!this.busy && this.title.trim().length > 0)
            .onClick(() => this.onSave(this.title))
          Button(t('controls.boardLibrary.openFromFile')).enabled(!this.busy).onClick(() => this.onImport())
        }.width('100%')
      }
    }
    .padding(16).width('92%').height('78%').constraintSize({ maxWidth: this.desktop ? 600 : 420 })
    .backgroundColor(panelBackground(this.dark, false)).borderRadius(14)
  }
}
