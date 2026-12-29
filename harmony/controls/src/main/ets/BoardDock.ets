import { t } from '@inkcanvas/core';
import { themeTokens } from './ThemeTokens';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { ShapeSymbol } from './ShapePicker';
import { SelectionRegionIcon } from './SelectionRegionIcon';
import { BoardDockLayout, boardDockLayout } from './MobileLayout';
import { HIGHLIGHTER_COLORS, PEN_COLORS_DARK, PEN_COLORS_LIGHT, packedSwatch, swatchMatches, Swatch } from './PenPaletteCatalog';

@Component
export struct BoardDock {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop availableWidth: number = 960;
  @Prop writingBar: boolean = false;
  @Prop uiScale: number = 1;
  @Prop zoom: number = 1;
  @Prop pageIndex: number = 0;
  @Prop pageCount: number = 1;
  @Prop layer: number = 0;
  @Prop layerCount: number = 1;
  @Prop selectedId: string = 'pen';
  @Prop lassoSelection: boolean = false;
  @Prop currentPacked: number = 0xFF000000;
  @Prop canUndo: boolean = false;
  @Prop canRedo: boolean = false;
  @Prop canClear: boolean = false;
  @Prop busy: boolean = false;
  @Prop sideBoard: boolean = false;
  @Prop showLabels: boolean = true;
  @Prop materialBlur: boolean = false;
  @Prop glassIntensity: number = 55;
  @Prop boardBackground: number = 0;
  @Prop boardPaperColor: string = '#FF1F1F1F';
  onCommand: (id: string) => void = () => {};
  onSelectionAnchor: (x: number) => void = () => {};
  @Prop shapeKind: number = -1;
  @Prop polygonCount: number = 5;
  @Prop shapeSticky: boolean = false;
  onOptions: (id: string) => void = () => {};
  onColor: (packed: number) => void = () => {};

  private layout(): BoardDockLayout {
    return boardDockLayout(this.availableWidth, this.writingBar ? 1 : this.uiScale);
  }

  private active(id: string): boolean {
    if (id === 'eraser') return this.selectedId.startsWith('eraser');
    if (id === 'boardSide') return this.sideBoard;
    return this.selectedId === id;
  }

  private available(id: string): boolean {
    if (this.busy) return false;
    if (id === 'pagePrev') return this.pageIndex > 0;
    if (id === 'pageNext') return this.pageIndex + 1 < this.pageCount;
    if (id === 'pageAdd') return this.pageCount < 99;
    if (id === 'undo') return this.canUndo;
    if (id === 'redo') return this.canRedo;
    if (id === 'clearPage') return this.canClear;
    return true;
  }

  private colors(): Swatch[] {
    const pens = this.dark ? PEN_COLORS_DARK : PEN_COLORS_LIGHT;
    const darkPaper = this.boardBackground === 0 || this.boardBackground === 4;
    const items = this.selectedId === 'highlighter' ?
      [HIGHLIGHTER_COLORS[2], HIGHLIGHTER_COLORS[3], HIGHLIGHTER_COLORS[0], HIGHLIGHTER_COLORS[5]] :
      [pens[darkPaper ? 1 : 0], pens[8], pens[2], pens[darkPaper ? 0 : 6]];
    return items.slice(0, this.layout().swatches);
  }

  private tint(): string {
    if (!this.materialBlur) return themeTokens(this.dark).surface;
    const alpha = Math.round(250 - Math.max(0, Math.min(100, this.glassIntensity)) * 0.33);
    return '#' + alpha.toString(16) + (this.dark ? '242529' : 'F6F7F9');
  }

  private accent(): string { return this.dark ? '#FF8BCEFF' : '#FF005FAD'; }
  private selectedFill(): string { return this.dark ? '#FF253F57' : '#FFDFEBF7'; }

  @Styles
  private surface() {
    .padding(5)
    .backgroundColor(this.writingBar ? Color.Transparent : this.tint())
    .borderRadius(9)
    .border({ width: this.writingBar ? 0 : 1, color: this.dark ? '#30FFFFFF' : '#26000000' })
    .backdropBlur(!this.writingBar && this.materialBlur ? 12 : 0)
    .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  @Builder
  private Command(id: string, label: string, glyph: number, writing: boolean = false) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 2 }) {
        Stack({ alignContent: Alignment.TopEnd }) {
          if (id === 'paper') {
            Row().width(23).height(18).borderRadius(3).backgroundColor(this.boardPaperColor)
              .border({ width: 1, color: themeTokens(this.dark).textSecondary })
          } else if (id === 'boardFormula') {
            Text('∑').fontSize(21).fontColor(themeTokens(this.dark).textPrimary)
          } else if (id === 'select') {
            SelectionRegionIcon({ lasso: this.lassoSelection,
              color: this.active(id) ? this.accent() : themeTokens(this.dark).textPrimary })
          } else {
            if (id === 'shapes' && this.shapeKind >= 0) {
              ShapeSymbol({ kind: this.shapeKind, sides: this.polygonCount, sticky: this.shapeSticky,
                ink: this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
            } else {
              IconGlyph({ symbol: '', fallback: label.substring(0, 1), size: this.useIconFont ? this.layout().cell * 0.44 : 15,
                color: this.active(id) ? this.accent() : themeTokens(this.dark).textPrimary, enabled: false,
                fluentCodepoint: glyph, regular: this.regularIcons, useIconFont: this.useIconFont })
            }
          }
          if ((id === 'pen' || id === 'highlighter') && this.active(id)) {
            Row().width(9).height(9).backgroundColor('#' + (this.currentPacked >>> 0).toString(16).padStart(8, '0'))
              .border({ radius: 5, width: 1, color: this.dark ? '#55FFFFFF' : '#33000000' }).offset({ x: 7, y: -3 })
          }
        }
        if (writing && this.showLabels) {
          Text(id === 'insertImage' ? t('app.board.insertImage') : id === 'insertVideo' ? t('app.board.insertVideo') : label)
            .maxLines(2).minFontSize(9).maxFontSize(11).fontSize(11).maxFontScale(1.15)
            .constraintSize({ maxHeight: 25, maxWidth: this.layout().labelWidth - 4 })
            .textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center)
            .fontColor(this.active(id) ? this.accent() : themeTokens(this.dark).textPrimary)
        }
      }.width('100%').justifyContent(FlexAlign.Center)
    }
    .padding(2).width(writing && this.showLabels ? this.layout().labelWidth : this.layout().cell)
    .height(this.layout().cell + (writing && this.showLabels ? 10 : 0))
    .borderRadius(7).backgroundColor(this.active(id) ? this.selectedFill() : Color.Transparent)
    .enabled(this.available(id)).opacity(this.available(id) ? 1 : 0.35)
    .accessibilityText(id === 'layers' ? t('app.board.layerLabel', this.layer + 1, this.layerCount) : label)
    .bindTips(id === 'layers' ? t('app.board.layerLabel', this.layer + 1, this.layerCount) : label)
    .id(id === 'shapes' ? 'ink-shapes' : 'BoardDock-' + id)
    .accessibilitySelected(this.active(id)).onClick(() => this.onCommand(id))
    .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onOptions(id)))
    .onAreaChange((_previous: Area, area: Area) => {
      if (id === 'select') this.onSelectionAnchor(Number(area.globalPosition.x));
    })
  }

  @Builder
  private Colors() {
    Row() {
      ForEach(this.colors(), (color: Swatch) => {
        Button({ type: ButtonType.Normal }) {
          Stack() {
            Row().width(24).height(24).backgroundColor('#' + packedSwatch(color).toString(16))
              .border({ radius: 12, width: 1, color: this.dark ? '#33FFFFFF' : '#20000000' })
            if (swatchMatches(packedSwatch(color), this.currentPacked)) {
              Text('✓').fontColor(color.R + color.G + color.B > 470 ? Color.Black : Color.White).fontSize(15)
            }
          }
        }
        .width(this.layout().cell).height(this.layout().cell).padding(0).borderRadius(7)
        .backgroundColor(swatchMatches(packedSwatch(color), this.currentPacked) ? this.selectedFill() : Color.Transparent)
        .accessibilityText(t(color.LabelKey)).bindTips(t(color.LabelKey))
        .accessibilitySelected(swatchMatches(packedSwatch(color), this.currentPacked))
        .onClick(() => this.onColor(packedSwatch(color)))
      }, (color: Swatch) => color.Name + packedSwatch(color))
      if (!this.writingBar && this.availableWidth >= 1220) {
        Divider().vertical(true).height(20).color(themeTokens(this.dark).stroke)
        this.Command('writingBar', t('settings.appearance.toolbar.topWriting'), WindowsGlyph.PenWpf)
      }
    }.surface()
  }

  @Builder
  private Head() {
    Row() {
      Row({ space: 10 }) {
        Row() {
          if (this.sideBoard) {
            this.Command('navigateBack', t('app.menu.backToMainBoard'), WindowsGlyph.Back)
          } else {
            this.Command('navigateBack', t('dialogs.common.back'), WindowsGlyph.Back)
          }
          this.Command('files', t('board.more.file'), WindowsGlyph.OpenStrokes)
          this.Command('save', t('board.more.save'), WindowsGlyph.SaveStrokes)
        }.surface()
        if (this.writingBar && this.availableWidth >= 830) {
          this.Command('writingBar', t('settings.appearance.toolbar.floating'), WindowsGlyph.FoldWpf)
        } else if (!this.writingBar && this.layout().swatches > 0) {
          this.Colors()
        }
      }.layoutWeight(1).justifyContent(FlexAlign.Start).hitTestBehavior(HitTestMode.Transparent)
      Row() {
        this.Command('pagePrev', t('board.toolbar.previousPage'), WindowsGlyph.PageLeft)
        Button({ type: ButtonType.Normal }) {
          Text((this.pageIndex + 1) + ' / ' + this.pageCount).fontColor(themeTokens(this.dark).textPrimary)
            .fontSize(14).maxLines(1).minFontSize(11).maxFontSize(14)
        }.width(72).height(this.layout().cell).padding(0).backgroundColor(Color.Transparent).borderRadius(7)
          .accessibilityText(t('board.toolbar.pageOverview') + ' ' + (this.pageIndex + 1) + ' / ' + this.pageCount)
          .bindTips(t('board.toolbar.pageOverview')).onClick(() => this.onCommand('pages'))
        this.Command('pageNext', t('board.toolbar.nextPage'), WindowsGlyph.PageRight)
        this.Command('pageAdd', t('board.toolbar.addPage'), WindowsGlyph.Add)
      }.surface()
      Row() {
        Row() {
          if (this.layout().zoomButtons) {
            this.Command('boardZoomOut', t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut)
          }
          Button({ type: ButtonType.Normal }) {
            Text(Math.round(this.zoom * 100) + '%').fontColor(themeTokens(this.dark).textPrimary)
              .fontSize(14).maxLines(1).minFontSize(10).maxFontSize(14)
          }.width(60).height(this.layout().cell).padding(0).backgroundColor(Color.Transparent).borderRadius(7)
            .accessibilityText(t('app.menu.boardNavigator') + ' ' + Math.round(this.zoom * 100) + '%')
            .bindTips(t('app.menu.boardNavigator')).onClick(() => this.onCommand('boardNavigator'))
          if (this.layout().zoomButtons) {
            this.Command('boardZoomIn', t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn)
          }
          this.Command('shareCanvas', t('app.mobile.shareImage'), WindowsGlyph.Share)
          this.Command('layers', t('app.module.inkLayers'), WindowsGlyph.MapLayers)
          if (this.layout().settings) {
            this.Command('settings', t('board.more.settings'), WindowsGlyph.Settings)
          }
        }.surface()
      }.layoutWeight(1).justifyContent(FlexAlign.End).hitTestBehavior(HitTestMode.Transparent)
    }.width('100%').height(this.layout().cell + 12).hitTestBehavior(HitTestMode.Transparent)
  }

  @Builder
  private Split() {
    Divider().vertical(true).height(24).width(1).color(this.dark ? '#38FFFFFF' : '#26000000')
      .margin({ left: 6, right: 6 })
  }

  @Builder
  private Tools() {
    Row() {
      this.Command('select', t('board.toolbar.select'), WindowsGlyph.SelectWpf, true)
      this.Command('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand, true)
      this.Split()
      this.Command('pen', t('board.dock.pen'), WindowsGlyph.PenWpf, true)
      this.Command('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf, true)
      this.Command('eraser', t('board.toolbar.eraser'), WindowsGlyph.Eraser, true)
      this.Command('shapes', t('board.toolbar.shape'), WindowsGlyph.ShapesWpf, true)
      if (this.layout().capacity >= 14) {
        this.Command('laser', t('app.menu.laser'), WindowsGlyph.Laser, true)
      }
      this.Command('clearPage', t('board.toolbar.clear'), WindowsGlyph.Delete, true)
      this.Command('undo', t('board.toolbar.undo'), WindowsGlyph.Undo, true)
      this.Command('redo', t('board.toolbar.redo'), WindowsGlyph.Redo, true)
      this.Split()
      if (this.layout().capacity >= 15) {
        this.Command('boardLibrary', t('app.module.library'), WindowsGlyph.Library, true)
      }
      this.Command('insertImage', t('board.toolbar.insertImage'), WindowsGlyph.InsertMedia, true)
      if (this.layout().capacity >= 16) {
        this.Command('insertVideo', t('board.file.insertVideo'), WindowsGlyph.Video, true)
      }
      if (this.layout().capacity >= 13) {
        this.Command('boardFormula', t('app.assistant.formulaLabel'), 0, true)
      }
      this.Command('paper', t('board.toolbar.canvas'), WindowsGlyph.BoardWpf, true)
      if (this.layout().capacity >= 17) {
        this.Command('boardSide', t('board.window.sideBoardTitle'), WindowsGlyph.BoardWpf, true)
      }
      this.Command('more', t('board.toolbar.more'), WindowsGlyph.More, true)
    }.surface()
  }

  build() {
    if (this.writingBar) {
      Row() {
        this.Head()
      }.width('100%').height(60).padding({ left: 8, right: 8 }).backgroundColor(themeTokens(this.dark).surface)
        .border({ width: { bottom: 0.5 }, color: themeTokens(this.dark).stroke })
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    } else {
      Column() {
        this.Head()
        this.Tools()
      }.width('100%').height('100%').padding(12).justifyContent(FlexAlign.SpaceBetween)
        .hitTestBehavior(HitTestMode.Transparent)
    }
  }
}
