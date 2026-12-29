import { t, PdfPagePlan, documentPageIndex } from '@inkcanvas/core';
import type { PdfOutlineItem } from '@inkcanvas/core';
import { KeyboardAvoidMode } from '@kit.ArkUI';
import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';
import { PageGallery } from './PageGallery';
import { PageNumbers } from './PageNumbers';
import { image } from '@kit.ImageKit';

@Component
export struct PdfThumbnail {
  @Prop page: number = 0;
  @Prop boxWidth: number = 52;
  @Prop boxHeight: number = 68;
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
      if (this.bitmap !== null) Image(this.bitmap).objectFit(ImageFit.Contain)
        .width((this.rotation % 180 ? this.boxHeight : this.boxWidth) - 6)
        .height((this.rotation % 180 ? this.boxWidth : this.boxHeight) - 6)
        .rotate({ angle: this.rotation })
      else Text((this.page + 1).toString()).fontColor('#626C79')
    }.width(this.boxWidth).height(this.boxHeight).backgroundColor('#FFF5F6FA').borderRadius(4)
      .onVisibleAreaChange([0, 0.1], (visible: boolean, ratio: number) => this.visible(visible ? ratio : 0))
  }
}

@Component
export struct PdfOrganizerPanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  private input: TextInputController = new TextInputController();
  private jumpInput: TextInputController = new TextInputController();
  @State private jump: string = '';
  @State private invalidJump: boolean = false;
  private keyboardMode: KeyboardAvoidMode = KeyboardAvoidMode.OFFSET;
  @State private typing: boolean = false;
  @Prop dark: boolean = false;
  @Prop @Watch('resizeGrid') viewWidth: number = 360;
  @Prop @Watch('resizeGrid') viewHeight: number = 700;
  @Prop @Watch('stepBack') backSignal: number = 0;
  @State private gallery: PageGallery = new PageGallery(360, 700);
  @State private discardOpen: boolean = false;
  @State private outputOpen: boolean = false;
  @State private outlineLoading: boolean = false;
  @State private showRange: boolean = false;
  private targetTab: number = -1;
  private pageRows: PageNumbers = new PageNumbers();
  private scroller: Scroller = new Scroller();
  private firstRow: number = 0;
  private lastRow: number = -1;
  private dragStart: number = -1;
  private dragEnd: number = -1;
  private dragPrevious: number[] = [];
  private dragRemove: boolean = false;
  @Prop office: boolean = false;
  @Prop startEditing: boolean = false;
  @Prop importOnly: boolean = false;
  @Prop shortWindow: boolean = false;
  @Prop count: number = 0;
  @Prop busy: boolean = false;
  @Prop canOrganize: boolean = true;
  @Prop canImport: boolean = true;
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
  loadOutline: () => Promise<PdfOutlineItem[]> = async () => [];
  private visible: boolean = false;

  aboutToAppear(): void {
    this.visible = true;
    this.keyboardMode = this.getUIContext().getKeyboardAvoidMode();
    this.getUIContext().setKeyboardAvoidMode(KeyboardAvoidMode.RESIZE_WITH_CARET);
    this.plan = new PdfPagePlan(this.count, this.current);
    this.editing = this.importOnly || this.office || this.startEditing;
    this.resizeGrid();
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.getUIContext().setKeyboardAvoidMode(this.keyboardMode);
  }

  private applyRange(): void {
    this.invalidRange = !this.plan.selectRange(this.range);
    if (!this.invalidRange) {
      this.range = '';
      this.input.stopEditing();
      this.followSelection(true);
    }
  }

  private goToPage(): void {
    const index = documentPageIndex(this.jump, this.count);
    this.invalidJump = index < 0;
    if (this.invalidJump) {
      this.jumpInput.setTextSelection(0, this.jump.length);
      return;
    }
    this.jumpInput.stopEditing();
    this.onNavigate(index);
  }


  private resizeGrid(): void {
    this.gallery = new PageGallery(this.viewWidth, this.viewHeight);
    this.pageRows.reset(Math.ceil(this.plan.order.length / this.gallery.columns));
    this.followSelection(true);
  }

  private anchorRow(): number {
    const source = this.editing && this.plan.selected.length ? this.plan.selected[0] : this.current;
    return this.gallery.row(this.plan.order.indexOf(source));
  }

  private followSelection(always: boolean = false): void {
    const row = this.anchorRow();
    if (!always && row >= this.firstRow && row < this.lastRow) return;
    setTimeout(() => {
      if (!this.visible || this.showOutline || this.pageRows.totalCount() <= row) return;
      this.scroller.scrollToIndex(row, false, ScrollAlign.CENTER);
    }, 32);
  }

  private stopInput(): void {
    if (this.typing) {
      this.input.stopEditing();
      this.jumpInput.stopEditing();
    }
    this.typing = false;
  }

  private stepBack(): void {
    if (!this.visible) return;
    if (this.progress.length) { this.onCancelImport(); return; }
    if (this.busy) return;
    if (this.discardOpen || this.outputOpen) {
      this.discardOpen = false;
      this.outputOpen = false;
    } else if (this.typing) this.stopInput();
    else if (this.showRange) this.showRange = false;
    else if (this.showOutline || (this.editing && !this.startEditing && !this.office && !this.importOnly)) this.tabTo(0);
    else this.tabTo(-1);
  }

  private tabTo(tab: number, discard: boolean = false): void {
    if (this.busy) return;
    this.stopInput();
    if (this.editing && tab !== 2 && this.plan.changed && !discard) {
      this.targetTab = tab;
      this.discardOpen = true;
      return;
    }
    this.discardOpen = false;
    this.outputOpen = false;
    if (tab < 0) { this.onClose(); return; }
    if (discard) {
      this.plan = new PdfPagePlan(this.count, this.current);
      this.pageRows.reset(Math.ceil(this.plan.order.length / this.gallery.columns));
    }
    this.editing = tab === 2;
    this.showOutline = tab === 1;
    this.showRange = false;
    this.invalidJump = false;
    this.invalidRange = false;
    if (this.showOutline && !this.bookmarks.length && !this.outlineLoading) {
      this.outlineLoading = true;
      void this.loadOutline().then(items => {
        if (this.visible) this.bookmarks = items;
      }).catch(() => {}).finally(() => { if (this.visible) this.outlineLoading = false; });
    } else if (!this.showOutline) this.followSelection(true);
  }

  private editPlan(id: string): void {
    if (this.busy) return;
    this.stopInput();
    const rows = this.pageRows.totalCount();
    if (id === 'undo') this.plan.undo();
    else if (id === 'redo') this.plan.redo();
    else if (id === 'reset') this.plan.reset();
    else if (id === 'delete') this.plan.remove();
    else if (id === 'left') this.plan.rotate(-90);
    else if (id === 'right') this.plan.rotate(90);
    else if (id === 'forward') this.plan.move(-1);
    else if (id === 'backward') this.plan.move(1);
    const next = Math.ceil(this.plan.order.length / this.gallery.columns);
    if (rows !== next) this.pageRows.reset(next);
    if (id !== 'left' && id !== 'right' && this.plan.selected.length === 1) this.followSelection();
  }

  private dragBegin(index: number): void {
    if ((!this.canOrganize && !this.canImport) || this.busy) return;
    this.stopInput();
    this.dragPrevious = this.editing ? this.plan.selected.slice() : [];
    this.dragStart = index;
    this.dragEnd = index;
    this.dragRemove = this.dragPrevious.includes(this.plan.order[index]);
    this.editing = true;
    this.plan.selectSpan(index, index, this.dragPrevious, this.dragRemove);
  }

  private dragUpdate(event: GestureEvent): void {
    if (this.dragStart < 0 || !event.fingerList.length) return;
    const finger = event.fingerList[0];
    const end = this.gallery.dragPosition(this.dragStart, finger.localX, finger.localY, this.plan.order.length);
    if (end === this.dragEnd) return;
    this.dragEnd = end;
    this.plan.selectSpan(this.dragStart, end, this.dragPrevious, this.dragRemove);
  }

  private finishDrag(): void {
    this.dragStart = -1;
    this.dragPrevious = [];
  }

  private exportCopy(selected: boolean): void {
    const order = selected ? this.plan.selected : this.plan.order;
    if (this.busy || !order.length || !this.canOrganize) return;
    this.outputOpen = false;
    this.onExport(order.slice(), this.plan.rotations.slice());
  }

  private finishLabel(label: string, count: number): string {
    return t(label) + '  ·  ' + t('modules.pdf.organizer.count', count);
  }

  private small(): boolean { return this.gallery.width < 650; }

  @Builder
  private ActionIcon(glyph: number, label: string, active: () => boolean, action: () => void) {
    Button({ type: ButtonType.Normal }) {
      ToolbarGlyph({ codepoint: glyph, iconSize: 20, color: themeTokens(this.dark).textPrimary,
        regular: this.regular, useIconFont: this.useIconFont })
    }.width(44).height(44).padding(0).borderRadius(8).backgroundColor(Color.Transparent)
      .enabled(active() && !this.busy).opacity(active() && !this.busy ? 1 : 0.32)
      .accessibilityText(label).bindTips(label).hoverEffect(HoverEffect.Highlight).onClick(action)
  }

  @Builder
  private Segment(tab: number, label: string, active: () => boolean) {
    Button({ type: ButtonType.Normal }) {
      Text(label).fontSize(14).minFontSize(11).maxFontSize(14).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        .fontWeight(active() ? FontWeight.Medium : FontWeight.Regular)
        .fontColor(active() ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
    }.layoutWeight(1).height(40).borderRadius(7).padding({ left: 5, right: 5 })
      .backgroundColor(active() ? themeTokens(this.dark).surface : Color.Transparent)
      .border({ radius: 7, width: active() ? 0.6 : 0, color: themeTokens(this.dark).stroke })
      .accessibilityText(label).accessibilitySelected(active()).enabled(!this.busy)
      .onClick(() => { if (!active()) this.tabTo(tab); })
  }

  @Builder
  private TitleRow() {
    Row({ space: 4 }) {
      this.ActionIcon(WindowsGlyph.Back, t('dialogs.common.back'), () => true, () => this.stepBack())
      if (this.importOnly || this.office || !this.small()) {
        Text(this.importOnly ? t('board.file.insertPdf') : this.office ? t('board.more.pageManagement') :
          t('modules.pdf.organizer.title'))
          .fontSize(18).fontWeight(FontWeight.Medium).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
      }
      if (!this.office && !this.importOnly) {
        Row() {
          this.Segment(0, t('modules.pdf.sidebar.tabPages'), () => !this.editing && !this.showOutline)
          this.Segment(1, t('modules.pdf.sidebar.tabOutline'), () => this.showOutline)
          if (this.canOrganize || this.canImport) {
            this.Segment(2, this.canOrganize ? t('controls.pdfOrganizer.organize') :
              t('modules.pdf.view.importToBoard'), () => this.editing)
          }
        }.width(this.small() ? 'auto' : 324).layoutWeight(this.small() ? 1 : 0)
          .padding(3).borderRadius(10).backgroundColor(themeTokens(this.dark).surfaceAlt)
        if (!this.small()) {
          Blank().layoutWeight(1)
        }
      }
    }.width('100%').height(this.shortWindow ? 48 : 58)
  }

  @Builder
  private LabelAction(label: () => string, active: () => boolean, action: () => void) {
    Button({ type: ButtonType.Normal }) {
      Text(label()).fontSize(14).fontColor(themeTokens(this.dark).accent).maxLines(1)
        .minFontSize(11).maxFontSize(14).textOverflow({ overflow: TextOverflow.Ellipsis })
    }.height(44).padding({ left: this.small() ? 7 : 11, right: this.small() ? 7 : 11 }).borderRadius(7)
      .constraintSize({ minWidth: 44, maxWidth: this.small() ? 68 : 126 }).backgroundColor(Color.Transparent)
      .enabled(active() && !this.busy).opacity(active() && !this.busy ? 1 : 0.38)
      .accessibilityText(label()).bindTips(label()).hoverEffect(HoverEffect.Highlight).onClick(action)
  }

  @Builder
  private PageJump() {
    Row({ space: this.small() ? 3 : 7 }) {
      this.LabelAction(() => t('modules.pdf.contextMenu.firstPage'), () => this.current > 0, () => this.onNavigate(0))
      TextInput({ text: this.jump, controller: this.jumpInput, placeholder: (this.current + 1).toString() })
        .layoutWeight(1).height(42).fontSize(15).padding({ left: 4, right: 4 }).textAlign(TextAlign.Center)
        .type(InputType.Number).enterKeyType(EnterKeyType.Go).maxLength(8)
        .fontColor(themeTokens(this.dark).textPrimary).placeholderColor(themeTokens(this.dark).textSecondary)
        .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(7)
        .border({ width: 1, radius: 7, color: this.invalidJump ? '#FFCD4545' : themeTokens(this.dark).stroke })
        .accessibilityText(t('board.pageNavigator.goToPage')).enabled(!this.busy)
        .onFocus(() => { this.typing = true; }).onBlur(() => { this.typing = false; })
        .onChange((text: string) => { this.jump = text; this.invalidJump = false; })
        .onSubmit(() => this.goToPage())
      Text('/ ' + this.count).fontSize(14).fontColor(themeTokens(this.dark).textSecondary)
      Button(t('board.pageNavigator.go'), { type: ButtonType.Normal })
        .fontSize(14).height(42).borderRadius(7).padding({ left: 9, right: 9 })
        .constraintSize({ minWidth: 46, maxWidth: this.small() ? 60 : 84 }).backgroundColor('#FF0067C0').fontColor(Color.White)
        .enabled(this.jump.length > 0 && !this.busy).opacity(this.jump.length > 0 && !this.busy ? 1 : 0.45)
        .onClick(() => this.goToPage())
      this.LabelAction(() => t('modules.pdf.contextMenu.lastPage'), () => this.current < this.count - 1, () => this.onNavigate(this.count - 1))
    }.width('100%').constraintSize({ maxWidth: 468 }).padding({ top: 3, bottom: 9 })
    if (this.invalidJump) {
      Text(t('modules.pdf.file.pageNotFound') + '  1 – ' + this.count).fontSize(13).width('100%')
        .fontColor(this.dark ? '#FFFFB4AB' : '#FFB42318')
    }
  }


  @Builder
  private RangeEntry() {
    TextInput({ text: this.range, placeholder: t('modules.pdf.module.rangePlaceholder'), controller: this.input })
      .layoutWeight(1).height(42).fontSize(14).padding({ left: 10, right: 10 })
      .fontColor(themeTokens(this.dark).textPrimary).placeholderColor(themeTokens(this.dark).textSecondary)
      .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(7)
      .border({ color: this.invalidRange ? '#FFCD4545' : themeTokens(this.dark).stroke, width: 1, radius: 7 })
      .accessibilityText(t('modules.pdf.module.rangePlaceholder')).maxLength(512).enabled(!this.busy)
      .onFocus(() => { this.typing = true; }).onBlur(() => { this.typing = false; })
      .onChange((text: string) => { this.range = text; this.invalidRange = false; })
      .enterKeyType(EnterKeyType.Done).onSubmit(() => this.applyRange())
    this.LabelAction(() => t('board.toolbar.select'), () => this.range.trim().length > 0, () => this.applyRange())
  }

  @Builder
  private EditAction(id: string, glyph: number, label: string, active: () => boolean) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 5 }) {
        ToolbarGlyph({ codepoint: glyph, iconSize: 19,
          color: id === 'delete' ? (this.dark ? '#FFFFB4AB' : '#FFB42318') : themeTokens(this.dark).textPrimary,
          regular: this.regular, useIconFont: this.useIconFont })
        if (!this.small()) {
          Text(label).fontSize(13).fontColor(id === 'delete' ? (this.dark ? '#FFFFB4AB' : '#FFB42318') :
            themeTokens(this.dark).textPrimary).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
            .flexShrink(1)
        }
      }
    }.layoutWeight(1).height(44).padding(2).borderRadius(6).backgroundColor(Color.Transparent)
      .accessibilityText(label).bindTips(label).hoverEffect(HoverEffect.Highlight)
      .enabled(active()).opacity(active() ? 1 : 0.32).onClick(() => this.editPlan(id))
  }

  @Builder
  private SelectionTools() {
    Row({ space: 1 }) {
      this.LabelAction(() => this.plan.selected.length === this.plan.order.length ?
        t('controls.selectionToolbar.deselect') : t('controls.selectionPalette.selectAll'), () => true,
        () => this.plan.selectAllOrNone())
      this.LabelAction(() => t('controls.selectionPalette.invert'), () => true, () => this.plan.invertSelection())
      if (!this.shortWindow && !this.small()) {
        this.RangeEntry()
      } else {
        if (this.shortWindow) {
          this.ActionIcon(WindowsGlyph.Search, t('modules.pdf.module.rangePlaceholder'), () => true,
            () => { this.showRange = !this.showRange; })
        }
        Blank()
      }
      if (this.canOrganize) {
        this.ActionIcon(WindowsGlyph.Undo, t('modules.pdf.organizer.undo'), () => this.plan.canUndo, () => this.editPlan('undo'))
        this.ActionIcon(WindowsGlyph.Redo, t('modules.pdf.organizer.redo'), () => this.plan.canRedo, () => this.editPlan('redo'))
        if (this.small() || this.shortWindow) {
          this.ActionIcon(WindowsGlyph.ReplayWpf, t('controls.pdfOrganizer.resetOrder'), () => this.plan.changed,
            () => this.editPlan('reset'))
        } else {
          this.LabelAction(() => t('controls.pdfOrganizer.resetOrder'), () => this.plan.changed, () => this.editPlan('reset'))
        }
      }
    }.layoutWeight(1).height(46)
  }

  @Builder
  private OrganizationTools() {
    Row() {
      this.EditAction('forward', WindowsGlyph.PageLeft, t('modules.pdf.organizer.forward'), () => this.plan.canMove(-1))
      this.EditAction('backward', WindowsGlyph.PageRight, t('modules.pdf.organizer.backward'), () => this.plan.canMove(1))
      Divider().vertical(true).height(18).color(themeTokens(this.dark).stroke)
      this.EditAction('left', 0xF140, t('modules.pdf.organizer.rotateLeft'), () => this.plan.selected.length > 0)
      this.EditAction('right', 0xF13E, t('modules.pdf.organizer.rotateRight'), () => this.plan.selected.length > 0)
      Divider().vertical(true).height(18).color(themeTokens(this.dark).stroke)
      this.EditAction('delete', WindowsGlyph.Delete, t('modules.pdf.organizer.delete'), () => this.plan.canRemove)
    }.height(44).layoutWeight(1).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }

  @Builder
  private EditBar() {
    if ((this.small() && !this.shortWindow) || this.showRange) {
      Row() { this.RangeEntry() }.width('100%').height(46)
    }
    if (this.invalidRange) {
      Text(t('modules.pdf.pageRange.invalid')).fontColor(this.dark ? '#FFFF9999' : '#FFB82020').fontSize(13)
        .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
    }
    if (!this.typing || !this.shortWindow) {
      Row({ space: 6 }) {
        this.SelectionTools()
        if (this.shortWindow && this.gallery.width >= 560 && this.canOrganize) this.OrganizationTools()
      }.width('100%')
      if ((!this.shortWindow || this.gallery.width < 560) && this.canOrganize) {
        Row({ space: 12 }) {
          if (!this.small()) {
            Text(t('modules.pdf.organizer.selectedCount', this.plan.selected.length, this.plan.order.length))
              .fontSize(14).fontColor(themeTokens(this.dark).textPrimary).fontWeight(FontWeight.Medium)
              .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).width('26%')
          }
          this.OrganizationTools()
        }.width('100%').padding({ top: 4, bottom: 8 })
      }
    }
  }

  @Builder
  private Tile(page: number, index: number) {
    Column() {
      Stack({ alignContent: Alignment.TopEnd }) {
        PdfThumbnail({ page: page, boxWidth: this.gallery.cell - 10, boxHeight: this.gallery.preview - 8,
          rotation: this.plan.rotations[page], load: this.loadThumbnail })
        if (this.editing) {
          Stack() {
            if (this.plan.selected.includes(page)) {
              ToolbarGlyph({ codepoint: WindowsGlyph.CheckMark, iconSize: 16, color: Color.White,
                regular: this.regular, useIconFont: this.useIconFont })
            }
          }.width(24).height(24).borderRadius(12).margin(5)
            .border({ radius: 12, width: 1, color: this.plan.selected.includes(page) ? '#FF0067C0' : '#FF8C96A0' })
            .backgroundColor(this.plan.selected.includes(page) ? '#FF0067C0' : '#EDFFFFFF')
        }
      }.width(this.gallery.cell).height(this.gallery.preview).padding(3).borderRadius(8)
        .backgroundColor(this.editing && this.plan.selected.includes(page) ? themeTokens(this.dark).accentSoft : '#FFF5F6FA')
        .border({ radius: 8, width: page === this.current ? 2 : 0.6,
          color: page === this.current ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
      Row({ space: 6 }) {
        Text(this.current === page && index === page ? t('modules.pdf.organizer.currentPage', index + 1) :
          (index + 1).toString()).fontSize(14).fontWeight(page === this.current ? FontWeight.Medium : FontWeight.Regular)
          .fontColor(page === this.current ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).flexShrink(1)
        if (page !== index) {
          Row({ space: 3 }) {
            ToolbarGlyph({ codepoint: WindowsGlyph.Back, symbol: 'chevron_left', iconSize: 12,
              color: themeTokens(this.dark).textSecondary, regular: this.regular, useIconFont: this.useIconFont })
            Text((page + 1).toString()).fontSize(12).fontColor(themeTokens(this.dark).textSecondary)
          }
        }
        if (this.plan.rotations[page] > 0) {
          Text(this.plan.rotations[page] + '°').fontSize(12).fontWeight(FontWeight.Medium)
            .fontColor(themeTokens(this.dark).accent)
        }
      }.height(32).width('100%').justifyContent(FlexAlign.Center)
    }.width(this.gallery.cell).borderRadius(8).focusable(true).accessibilityGroup(true)
      .accessibilityText(this.editing ? t('modules.pdf.organizer.selectPage', index + 1) :
        t('modules.pdf.view.pageLabel', index + 1))
      .accessibilitySelected(this.editing ? this.plan.selected.includes(page) : page === this.current)
      .enabled(!this.busy).onClick(() => {
        if (this.editing) this.plan.toggle(page);
        else this.onNavigate(page);
      })
      .gesture(GestureGroup(GestureMode.Sequence,
        LongPressGesture({ repeat: false, duration: 400 }).onAction(() => this.dragBegin(index)),
        PanGesture({ distance: 4 }).onActionUpdate((e: GestureEvent) => this.dragUpdate(e))
          .onActionEnd(() => this.finishDrag())).onCancel(() => this.finishDrag()))
  }

  @Builder
  private Thumbnails() {
    List({ space: this.gallery.gap, scroller: this.scroller, initialIndex: this.anchorRow() }) {
      LazyForEach(this.pageRows, (row: number) => {
        ListItem() {
          Row({ space: this.gallery.gap }) {
            ForEach(this.plan.order.slice(row * this.gallery.columns, (row + 1) * this.gallery.columns),
              (page: number, col: number) => {
                this.Tile(page, row * this.gallery.columns + col)
              }, (page: number, col: number) => page.toString() + '-' + col + '-' + this.gallery.columns)
          }.width('100%')
        }
      }, (row: number) => row.toString())
    }.layoutWeight(1).width('100%').scrollBar(BarState.Auto).cachedCount(1)
      .accessibilityText(t('modules.pdf.organizer.gridName'))
      .onScrollIndex((first: number, last: number) => { this.firstRow = first; this.lastRow = last; })
  }

  @Builder
  private Outline() {
    if (this.outlineLoading) {
      Column() { LoadingProgress().width(36).height(36) }.layoutWeight(1).justifyContent(FlexAlign.Center)
    } else if (!this.bookmarks.length) {
      Text(t('modules.pdf.sidebar.noBookmarks')).layoutWeight(1).fontSize(15).fontColor(themeTokens(this.dark).textSecondary)
    } else {
      List({ space: 4 }) {
        ForEach(this.bookmarks, (item: PdfOutlineItem) => {
          ListItem() {
            Row({ space: 8 }) {
              Text(item.title).fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
                .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              Text(t('modules.pdf.view.pageLabel', item.page + 1)).fontSize(13).fontColor(themeTokens(this.dark).accent)
            }.width('100%').padding({ left: 8 + Math.min(6, item.depth) * 12, right: 8 })
              .constraintSize({ minHeight: 48 }).borderRadius(7)
              .backgroundColor(item.page === this.current ? themeTokens(this.dark).accentSoft : Color.Transparent)
              .focusable(true).enabled(!this.busy).onClick(() => this.onNavigate(item.page))
          }
        }, (item: PdfOutlineItem, index: number) => index.toString())
      }.layoutWeight(1).width('100%')
    }
  }

  @Builder
  private Output(label: () => string, primary: boolean, active: () => boolean, action: () => void) {
    Button({ type: ButtonType.Normal }) {
      Text(label()).fontSize(14).minFontSize(12).maxFontSize(14).fontWeight(FontWeight.Medium)
        .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center)
        .fontColor(primary ? Color.White : themeTokens(this.dark).textPrimary)
    }.height(46).layoutWeight(1).padding({ left: 6, right: 6 }).borderRadius(8)
      .enabled(active() && !this.busy).opacity(active() && !this.busy ? 1 : 0.38)
      .backgroundColor(primary ? '#FF0067C0' : themeTokens(this.dark).surfaceAlt)
      .border({ radius: 8, width: primary ? 0 : 0.6, color: themeTokens(this.dark).stroke })
      .accessibilityText(label()).bindTips(label()).onClick(action)
  }

  @Builder
  private Footer() {
    Divider().color(themeTokens(this.dark).stroke)
    Row({ space: 10 }) {
      if (!this.small() && !this.shortWindow) {
        Text(this.canOrganize ? t('app.pdf.organizerScope') :
          t('modules.pdf.organizer.selectedCount', this.plan.selected.length, this.plan.order.length))
          .fontSize(13).maxLines(3).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(themeTokens(this.dark).textSecondary).layoutWeight(1)
      }
      Row({ space: 8 }) {
        if (this.canImport) {
          this.Output(() => this.finishLabel('modules.pdf.view.importToBoard', this.plan.selected.length), !this.canOrganize,
            () => this.plan.selected.length > 0, () => this.onImport(this.plan.selected.slice(), this.plan.rotations.slice()))
        }
        if (this.canOrganize) {
          this.Output(() => this.finishLabel('controls.pdfOrganizer.saveCopy', this.plan.order.length), true,
            () => this.plan.order.length > 0, () => {
              if (this.plan.selected.length && this.plan.selected.length !== this.plan.order.length) this.outputOpen = true;
              else this.exportCopy(false);
            })
        }
      }.width(this.small() || this.shortWindow ? '100%' : this.canImport && this.canOrganize ? 418 : 195)
    }.height(this.shortWindow ? 50 : 66).width('100%')
  }

  @Builder
  private Confirmation() {
    Stack() {
      Row().width('100%').height('100%').backgroundColor('#40000000').onClick(() => this.stepBack())
      Column({ space: 16 }) {
        Text(this.outputOpen ? t('controls.pdfOrganizer.saveCopy') :
          t('modules.pdf.organizer.title') + t('modules.pdf.close.unsavedSuffix'))
          .fontSize(18).fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary)
          .width('100%').maxLines(3).textOverflow({ overflow: TextOverflow.Ellipsis })
        if (!this.shortWindow) {
          Text(t('app.pdf.organizerScope')).fontSize(14).fontColor(themeTokens(this.dark).textSecondary)
            .width('100%').maxLines(4).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
        if (this.outputOpen) {
          Row({ space: 8 }) {
            this.Output(() => this.finishLabel('controls.a11y.selected', this.plan.selected.length), false, () => true,
              () => this.exportCopy(true))
            this.Output(() => this.finishLabel('app.office.allPages', this.plan.order.length), true, () => true,
              () => this.exportCopy(false))
          }.width('100%')
          this.LabelAction(() => t('dialogs.common.cancel'), () => true, () => this.stepBack())
        } else {
          Row({ space: 8 }) {
            this.Output(() => t('dialogs.common.discardChanges'), false, () => true, () => this.tabTo(this.targetTab, true))
            this.Output(() => t('dialogs.common.cancel'), true, () => true, () => this.stepBack())
          }.width('100%')
        }
      }.width('92%').constraintSize({ maxWidth: 408 }).borderRadius(16).padding(20)
        .backgroundColor(themeTokens(this.dark).surface).shadow({ radius: 22, color: '#25000000', offsetY: 6 })
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    }.width('100%').height('100%')
  }

  build() {
    Stack() {
      Column() {
        if (!this.typing || !this.shortWindow) this.TitleRow()
        if (this.progress.length > 0) {
          Row({ space: 8 }) {
            LoadingProgress().width(20).height(20)
            Text(this.progress).fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
            Button(t('dialogs.common.cancel')).onClick(() => this.onCancelImport())
          }.width('100%')
        }
        if (this.showOutline) {
          this.Outline()
        } else {
          if (this.editing && !this.busy) this.EditBar()
          else if (!this.busy && this.count > 1) this.PageJump()
          this.Thumbnails()
          if (this.editing && !this.busy && !this.typing) this.Footer()
        }
      }.width('100%').height('100%').padding({ left: this.gallery.padding, right: this.gallery.padding,
        top: this.shortWindow ? 0 : 6, bottom: this.editing ? 0 : 8 })
        .accessibilityLevel(this.discardOpen || this.outputOpen ? 'no-hide-descendants' : 'auto')
        .enabled(!this.discardOpen && !this.outputOpen)
      if (this.discardOpen || this.outputOpen) this.Confirmation()
    }.width(this.gallery.width).height(this.gallery.height)
      .constraintSize({ maxWidth: '100%', maxHeight: '100%' })
      .backgroundColor(themeTokens(this.dark).surface)
      .borderRadius(this.viewWidth < 650 || this.shortWindow ? 0 : 16)
      .shadow({ radius: 24, color: '#27000000', offsetY: 6 })
      .clip(true).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
