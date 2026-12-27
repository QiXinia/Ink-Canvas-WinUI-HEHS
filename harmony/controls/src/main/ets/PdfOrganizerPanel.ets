import { t, PdfPagePlan } from '@inkcanvas/core';
import type { PdfOutlineItem } from '@inkcanvas/core';
import { KeyboardAvoidMode } from '@kit.ArkUI';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';
import { panelBackground } from './PanelStyle';
import { image } from '@kit.ImageKit';

@Component
struct PdfThumbnail {
  @Prop page: number = 0;
  @Prop rotation: number = 0;
  load: (index: number) => Promise<image.PixelMap | null> = async () => null;
  @State bitmap: image.PixelMap | null = null;
  private generation: number = 0;

  private visible(ratio: number): void {
    if (ratio <= 0) {
      this.release();
      return;
    }
    if (this.bitmap !== null) return;
    const generation = ++this.generation;
    void this.load(this.page).then(bitmap => {
      if (generation === this.generation) this.bitmap = bitmap;
      else if (bitmap !== null) void bitmap.release();
    }).catch(() => {});
  }

  private release(): void {
    this.generation++;
    const bitmap = this.bitmap;
    this.bitmap = null;
    if (bitmap !== null) setTimeout(() => { void bitmap.release(); }, 100);
  }

  aboutToDisappear(): void { this.release(); }

  build() {
    Stack() {
      if (this.bitmap !== null) Image(this.bitmap).objectFit(ImageFit.Contain).width('85%').height('85%')
        .rotate({ angle: this.rotation })
      else Text((this.page + 1).toString()).fontColor('#626C79')
    }.width(52).height(68).backgroundColor('#FFF5F6FA').borderRadius(4)
      .onVisibleAreaChange([0, 0.1], (visible: boolean, ratio: number) => this.visible(visible ? ratio : 0))
  }
}

@Component
export struct PdfOrganizerPanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  private input: TextInputController = new TextInputController();
  private keyboardMode: KeyboardAvoidMode = KeyboardAvoidMode.OFFSET;
  @State private typing: boolean = false;
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop office: boolean = false;
  @Prop shortWindow: boolean = false;
  @Prop count: number = 0;
  @Prop busy: boolean = false;
  @Prop current: number = 0;
  onExport: (order: number[], rotations: number[]) => void = () => {};
  onNavigate: (index: number) => void = () => {};
  loadThumbnail: (index: number) => Promise<image.PixelMap | null> = async () => null;
  onClose: () => void = () => {};
  @Prop progress: string = '';
  onImport: (selected: number[], rotations: number[]) => void = () => {};
  onCancelImport: () => void = () => {};
  @State private plan: PdfPagePlan = new PdfPagePlan(0);
  @State private editing: boolean = false;
  @State private range: string = '';
  @State private invalidRange: boolean = false;
  @State showOutline: boolean = false;
  @State bookmarks: PdfOutlineItem[] = [];
  loadOutline: () => PdfOutlineItem[] = () => [];

  aboutToAppear(): void {
    this.keyboardMode = this.getUIContext().getKeyboardAvoidMode();
    this.getUIContext().setKeyboardAvoidMode(KeyboardAvoidMode.RESIZE_WITH_CARET);
    this.plan = new PdfPagePlan(this.count, this.current);
    this.editing = this.office;
  }

  aboutToDisappear(): void { this.getUIContext().setKeyboardAvoidMode(this.keyboardMode); }

  private applyRange(): void {
    this.invalidRange = !this.plan.selectRange(this.range);
    if (!this.invalidRange) {
      this.range = '';
      this.input.stopEditing();
    }
  }

  @Builder
  private action(label: string, enabled: boolean, run: () => void) {
    Text(t(label)).fontSize(14).height(48).padding({ left: 11, right: 11 })
      .constraintSize({ minWidth: 48, maxWidth: 140 }).textAlign(TextAlign.Center)
      .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(10)
      .fontColor(label === 'modules.pdf.organizer.delete' ?
        (this.dark ? '#FFFFB4AB' : '#FFB42318') : themeTokens(this.dark).textPrimary)
      .enabled(enabled && !this.busy).focusable(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.38)
      .accessibilityText(t(label)).bindTips(t(label)).onClick(run)
  }

  @Builder
  private RangeInput() {
    TextInput({ text: this.range, placeholder: t('modules.pdf.module.rangePlaceholder'), controller: this.input })
      .width(this.shortWindow ? 142 : '60%').layoutWeight(this.shortWindow ? 0 : 1).height(48)
      .accessibilityText(t('modules.pdf.module.rangePlaceholder')).padding({ left: 10, right: 10 })
      .border({ color: this.invalidRange ? '#FFE24D4D' : Color.Transparent, width: 1, radius: 12 })
      .maxLength(512).enabled(!this.busy).onFocus(() => { this.typing = true; }).onBlur(() => { this.typing = false; })
      .onChange((text: string) => { this.range = text; this.invalidRange = false; })
      .onSubmit(() => this.applyRange())
    Row() {
      IconGlyph({ symbol: '', fallback: '✓', size: 21, color: '#FFFFFFFF', enabled: false,
        fluentCodepoint: 0xF295, regular: this.regular, useIconFont: this.useIconFont })
    }.width(48).height(48).justifyContent(FlexAlign.Center).borderRadius(12)
      .backgroundColor('#FF0067C0').enabled(!this.busy && this.range.trim().length > 0)
      .opacity(!this.busy && this.range.trim().length > 0 ? 1 : 0.42)
      .accessibilityText(t('board.common.confirm')).bindTips(t('board.common.confirm'))
      .focusable(true).onClick(() => this.applyRange())
  }

  @Builder
  private editBar() {
    if (!this.shortWindow) {
      Row({ space: 6 }) {
        this.RangeInput()
      }.width('100%')
    }
    if (this.invalidRange) {
      Text(t('modules.pdf.pageRange.invalid')).fontColor(this.dark ? '#FFFF9999' : '#FFB82020').fontSize(13)
        .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
    }
    Scroll() {
      Row({ space: 6 }) {
        if (this.shortWindow) {
          this.RangeInput()
        }
        this.action(this.plan.selected.length === this.plan.order.length ?
          'controls.selectionToolbar.deselect' : 'controls.selectionPalette.selectAll', true, () => this.plan.selectAllOrNone())
        this.action('modules.pdf.organizer.forward', this.plan.canMove(-1), () => this.plan.move(-1))
        this.action('modules.pdf.organizer.backward', this.plan.canMove(1), () => this.plan.move(1))
        this.action('modules.pdf.organizer.rotateLeft', this.plan.selected.length > 0, () => this.plan.rotate(-90))
        this.action('modules.pdf.organizer.rotateRight', this.plan.selected.length > 0, () => this.plan.rotate(90))
        this.action('modules.pdf.organizer.delete', this.plan.canRemove, () => this.plan.remove())
        this.action('modules.pdf.organizer.undoLabel', this.plan.canUndo, () => this.plan.undo())
        this.action('modules.pdf.organizer.redoLabel', this.plan.canRedo, () => this.plan.redo())
        this.action('controls.pdfOrganizer.resetOrder', this.plan.canUndo || this.plan.canRedo, () => this.plan.reset())
      }
    }.width('100%').scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto)
  }

  build() {
    Column({ space: this.shortWindow ? 3 : 8 }) {
      if (!this.shortWindow || !this.typing) {
        Row({ space: 6 }) {
          if (this.editing || this.office) {
            Text(this.editing ? t('modules.pdf.organizer.selectedCount', this.plan.selected.length, this.plan.order.length) :
              t('board.more.pageManagement')).fontSize(15).fontWeight(FontWeight.Medium)
              .maxLines(2).layoutWeight(1).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(themeTokens(this.dark).textPrimary)
          } else {
            Text(t('modules.pdf.sidebar.tabPages')).layoutWeight(1).enabled(!this.busy).textAlign(TextAlign.Center)
              .height(48).fontSize(14).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .backgroundColor(this.showOutline ? Color.Transparent : themeTokens(this.dark).accentSoft).borderRadius(10)
              .fontColor(themeTokens(this.dark).textPrimary).focusable(true).onClick(() => { this.showOutline = false; })
            Text(t('modules.pdf.sidebar.tabOutline')).layoutWeight(1).enabled(!this.busy).textAlign(TextAlign.Center)
              .height(48).fontSize(14).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .backgroundColor(this.showOutline ? themeTokens(this.dark).accentSoft : Color.Transparent).borderRadius(10)
              .fontColor(themeTokens(this.dark).textPrimary).focusable(true).onClick(() => {
                if (!this.showOutline) this.bookmarks = this.loadOutline();
                this.showOutline = true;
              })
          }
          if (!this.showOutline) {
            this.action(this.editing ? 'controls.pdfOrganizer.browse' : 'controls.pdfOrganizer.organize', true,
              () => { this.editing = !this.editing; this.invalidRange = false; })
          }
          Row() {
            IconGlyph({ symbol: '', fallback: '×', size: 21, color: themeTokens(this.dark).textPrimary,
              enabled: false, fluentCodepoint: WindowsGlyph.Close, regular: this.regular, useIconFont: this.useIconFont })
          }.width(48).height(48).justifyContent(FlexAlign.Center).enabled(!this.busy)
            .focusable(!this.busy).accessibilityText(t('dialogs.common.close')).bindTips(t('dialogs.common.close'))
            .onClick(() => this.onClose())
        }.width('100%')
      }
      if (this.progress.length > 0) {
        Row({ space: 8 }) {
          LoadingProgress().width(20).height(20)
          Text(this.progress).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
          Button(t('dialogs.common.cancel')).onClick(() => this.onCancelImport())
        }.width('100%')
      }
      if (this.showOutline) {
        if (this.bookmarks.length === 0) {
          Text(t('modules.pdf.sidebar.noBookmarks')).layoutWeight(1).fontColor(this.dark ? Color.White : Color.Black)
        } else {
          List({ space: 6 }) {
            ForEach(this.bookmarks, (item: PdfOutlineItem, index: number) => {
              ListItem() {
                Row({ space: 8 }) {
                  Text(item.title).fontColor(this.dark ? Color.White : Color.Black).layoutWeight(1)
                    .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
                  Text(t('modules.pdf.view.pageLabel', item.page + 1)).fontSize(13)
                    .fontColor(this.dark ? '#A6D4FF' : '#005FB8')
                }.width('100%').padding({ left: 8 + Math.min(6, item.depth) * 12, right: 8 })
                  .constraintSize({ minHeight: 48 }).borderRadius(6)
                  .backgroundColor(item.page === this.current ? '#248093B5' : Color.Transparent)
                  .enabled(!this.busy).onClick(() => this.onNavigate(item.page))
              }
            }, (item: PdfOutlineItem, index: number) => index.toString())
          }.layoutWeight(1).width('100%')
        }
      } else {
        if (this.editing && !this.busy) {
          this.editBar()
          if (!this.shortWindow) {
            Text(t('app.pdf.organizerScope')).fontSize(12).fontColor(themeTokens(this.dark).textSecondary)
              .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).width('100%')
          }
        } else if (!this.shortWindow && !this.busy) {
          Text(t('modules.pdf.organizer.count', this.plan.order.length)).fontSize(14)
            .fontColor(themeTokens(this.dark).textSecondary).width('100%')
        }
        List({ space: 6 }) {
          ForEach(this.plan.order, (page: number, index: number) => {
            ListItem() {
              Row({ space: 10 }) {
                if (this.editing) {
                  Checkbox().select(this.plan.selected.includes(page))
                    .accessibilityText(t('modules.pdf.organizer.selectPage', index + 1))
                    .onChange((selected: boolean) => {
                      if (selected !== this.plan.selected.includes(page)) this.plan.toggle(page);
                    })
                }
                Row({ space: 10 }) {
                  PdfThumbnail({ page, rotation: this.plan.rotations[page], load: this.loadThumbnail })
                  Column({ space: 4 }) {
                    Text(t('modules.pdf.view.pageLabel', index + 1))
                      .fontColor(this.dark ? Color.White : Color.Black).fontSize(16)
                    if (index !== page) {
                      Text('← ' + t('modules.pdf.view.pageLabel', page + 1))
                        .fontSize(12).fontColor(this.dark ? '#CECECE' : '#555555')
                    }
                  }.layoutWeight(1).alignItems(HorizontalAlign.Start)
                  if (this.plan.rotations[page]) {
                    Text(this.plan.rotations[page].toString() + '°').fontColor(this.dark ? '#A6D4FF' : '#005FB8')
                  }
                }.layoutWeight(1).onClick(() => {
                  if (this.editing) this.plan.toggle(page);
                  else this.onNavigate(page);
                })
              }.width('100%').padding(6).borderRadius(6).enabled(!this.busy)
                .backgroundColor((this.editing ? this.plan.selected.includes(page) : page === this.current) ?
                  '#328093B5' : Color.Transparent)
            }
          }, (page: number, index: number) => page.toString() + ':' + index)
        }.layoutWeight(1).width('100%')
        if (this.editing && !this.busy && !this.typing) {
          Row({ space: 8 }) {
            Text(t('modules.pdf.view.importToBoard')).layoutWeight(1).fontSize(14).height(48)
              .textAlign(TextAlign.Center).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(themeTokens(this.dark).textPrimary).backgroundColor(themeTokens(this.dark).surfaceAlt)
              .borderRadius(12).focusable(this.plan.selected.length > 0).opacity(this.plan.selected.length > 0 ? 1 : 0.4)
              .enabled(!this.busy && this.plan.selected.length > 0)
              .onClick(() => this.onImport(this.plan.selected.slice(), this.plan.rotations.slice()))
            Text(t('controls.pdfOrganizer.saveCopy')).layoutWeight(1).fontSize(14).height(48)
              .textAlign(TextAlign.Center).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor(Color.White).backgroundColor('#FF0067C0').borderRadius(12)
              .focusable(this.plan.order.length > 0).bindTips(t('app.pdf.organizerScope'))
              .enabled(!this.busy && this.plan.order.length > 0)
              .onClick(() => this.onExport(this.plan.order.slice(), this.plan.rotations.slice()))
          }.width('100%')
        }
      }
    }.padding(this.shortWindow ? 6 : 10).width(this.shortWindow ? '98%' : '95%').height(this.shortWindow ? '98%' : '94%')
    .constraintSize({ maxWidth: this.desktop || this.shortWindow ? 660 : 480 })
    .borderRadius(14).backgroundColor(panelBackground(this.dark, false))
  }
}
