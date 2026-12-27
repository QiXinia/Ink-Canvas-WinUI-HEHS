import { t } from '@inkcanvas/core';
import { ThemeTokens, themeTokens } from './ThemeTokens';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';

@Component
export struct BoardDock {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop tablet: boolean = false;
  @Prop desktop: boolean = false;
  @Prop uiScale: number = 1;
  @Prop zoom: number = 1;
  @Prop pageIndex: number = 0;
  @Prop pageCount: number = 1;
  @Prop boardBackground: number = 0;
  @Prop selectedId: string = 'pen';
  @Prop materialBlur: boolean = false;
  @Prop glassIntensity: number = 55;
  onCommand: (id: string) => void = (id: string) => {
    void id;
  };

  private tokens(): ThemeTokens {
    return themeTokens(this.dark);
  }

  private alphaHex(alpha: number): string {
    const value = Math.max(0, Math.min(255, Math.round(alpha)));
    const hex = value.toString(16).toUpperCase();
    return hex.length === 1 ? '0' + hex : hex;
  }

  private dockTint(): string {
    const intensity = Math.min(100, Math.max(0, this.glassIntensity));
    const alpha = 0.9 - intensity * 0.005;
    return this.dark
      ? ('#' + this.alphaHex(alpha * 255) + '14161C')
      : ('#' + this.alphaHex(alpha * 255) + 'FFFFFF');
  }

  private glassRadius(): number {
    return 2 + Math.min(100, Math.max(0, this.glassIntensity)) * 0.32;
  }

  private backgroundLabel(): string {
    if (this.boardBackground === 1) return t('board.dock.bgWhite');
    if (this.boardBackground === 2) return t('board.dock.bgGrid');
    if (this.boardBackground === 3) return t('board.dock.bgLined');
    return t('board.dock.bgBlack');
  }

  private scaleFactor(): number {
    return Math.max(1, this.uiScale);
  }

  @Builder
  DockButton(id: string, label: string, fallback: string, active: boolean, codepoint: number = 0) {
    Column() {
      IconGlyph({
        symbol: '',
        fallback: fallback,
        size: (id === 'boardFormula' || (this.useIconFont && codepoint > 0) ? 20 : 12) * this.scaleFactor(),
        color: active ? '#FF05070C' : this.tokens().textPrimary,
        enabled: false,
        fluentCodepoint: codepoint,
        regular: this.regularIcons,
        useIconFont: this.useIconFont
      })
    }
    .constraintSize({ minWidth: 44, minHeight: 44 })
    .padding({ left: 4 * this.scaleFactor(), right: 4 * this.scaleFactor() })
    .justifyContent(FlexAlign.Center)
    .backgroundColor(active ? '#FF38E1FF' : (this.dark ? '#14FFFFFF' : '#0F000000'))
    .borderRadius(this.tokens().buttonRadius)
    .accessibilityText(label)
    .bindTips(label)
    .onClick(() => this.onCommand(id))
  }

  @Builder
  PageButtons() {
    Row({ space: 3 * this.scaleFactor() }) {
      this.DockButton('pagePrev', t('board.toolbar.previousPage'), '‹', false, WindowsGlyph.PageLeft)
      Text((this.pageIndex + 1) + '/' + this.pageCount)
        .fontSize(12 * this.scaleFactor())
        .fontColor(this.tokens().textPrimary)
        .maxLines(1)
        .constraintSize({ minWidth: 44 })
        .height(44)
        .textAlign(TextAlign.Center)
      this.DockButton('pageNext', t('board.toolbar.nextPage'), '›', false, WindowsGlyph.PageRight)
      this.DockButton('pageAdd', t('board.toolbar.addPage'), '＋', false, WindowsGlyph.AddPage)
      this.DockButton('pageRemove', t('board.page.deleteTitle'),
        t('board.page.deleteTitle').substring(0, 1), false, WindowsGlyph.Delete)
    }
    .padding(6 * this.scaleFactor())
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  WritingButtons() {
    Row({ space: 3 * this.scaleFactor() }) {
      this.DockButton('pen', t('board.dock.pen'), t('board.dock.pen').substring(0, 1),
        this.selectedId === 'pen', WindowsGlyph.PenWpf)
      this.DockButton('eraserCircle', t('board.toolbar.eraser'), t('board.toolbar.eraser').substring(0, 1),
        this.selectedId === 'eraserCircle' || this.selectedId === 'eraserStroke', WindowsGlyph.Eraser)
      this.DockButton('boardSelect', t('board.dock.selectObject'),
        t('board.dock.selectObject').substring(0, 1), this.selectedId === 'select', WindowsGlyph.SelectWpf)
      this.DockButton('mouse', t('modules.infinite.command.pan'), '✋',
        this.selectedId === 'mouse', WindowsGlyph.Hand)
      this.DockButton('undo', t('board.toolbar.undo'), '↶', false, WindowsGlyph.Undo)
      this.DockButton('redo', t('board.toolbar.redo'), '↷', false, WindowsGlyph.Redo)
    }
    .padding(6 * this.scaleFactor())
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  BoardEditButtons() {
    Row({ space: 3 * this.scaleFactor() }) {
      this.DockButton('clearPage', t('board.dock.clearPageInk'),
        t('board.dock.clearPageInk').substring(0, 1), false, WindowsGlyph.Delete)
      this.DockButton('bgCycle', t('board.dock.cycleBackground'), this.backgroundLabel(), false)
    }
    .padding(6 * this.scaleFactor())
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  ViewButtons() {
    Row({ space: 3 * this.scaleFactor() }) {
      this.DockButton('boardZoomOut', t('modules.infinite.command.zoomOut'), '−', false, WindowsGlyph.ZoomOut)
      Text(Math.round(this.zoom * 100) + '%')
        .fontSize(11 * this.scaleFactor())
        .fontColor(this.tokens().textPrimary)
        .width(44 * this.scaleFactor())
        .height(44)
        .maxLines(1)
        .textAlign(TextAlign.Center)
      this.DockButton('boardZoomIn', t('modules.infinite.command.zoomIn'), '+', false, WindowsGlyph.ZoomIn)
      this.DockButton('fitContent', t('modules.infinite.command.fitContent'), '⊡', false, WindowsGlyph.FitPage)
      this.DockButton('boardNavigator', t('app.menu.boardNavigator'), '⌖', false, WindowsGlyph.SlideList)
    }
    .padding(6 * this.scaleFactor())
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  FileButtons() {
    Row({ space: 3 * this.scaleFactor() }) {
      this.DockButton('boardTools', t('board.dock.tools'), '⋯', false, WindowsGlyph.Tools)
      this.DockButton('boardFormula', t('app.assistant.formulaLabel'), '∑', false)
      this.DockButton('insertImage', t('board.toolbar.insertImage'),
        t('board.toolbar.insertImage').substring(0, 1), false, WindowsGlyph.InsertMedia)
      this.DockButton('insertVideo', t('board.file.insertVideo'),
        t('board.file.insertVideo').substring(0, 1), false, WindowsGlyph.Video)
      this.DockButton('save', t('board.more.save'), t('board.more.save').substring(0, 1),
        false, WindowsGlyph.SaveStrokes)
      this.DockButton('open', t('board.more.open'), t('board.more.open').substring(0, 1),
        false, WindowsGlyph.OpenStrokes)
      this.DockButton('exit', t('board.dock.exitBoard'), t('board.dock.exitBoard').substring(0, 1),
        false, WindowsGlyph.ExitBoard)
    }
    .padding(6 * this.scaleFactor())
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  TabletDock() {
    Column({ space: 4 }) {
      Row({ space: 6 }) {
        this.PageButtons()
        Blank()
        Row({ space: 2 }) {
          this.DockButton('boardNavigator', t('app.menu.boardNavigator'), '⌖', false, WindowsGlyph.SlideList)
          this.DockButton('fitContent', t('modules.infinite.command.fitContent'), '⊡', false, WindowsGlyph.FitPage)
          this.DockButton('save', t('board.more.save'), t('board.more.save').substring(0, 1),
            false, WindowsGlyph.SaveStrokes)
          this.DockButton('exit', t('board.dock.exitBoard'), t('board.dock.exitBoard').substring(0, 1),
            false, WindowsGlyph.ExitBoard)
        }
        .padding(4)
        .backgroundColor(this.dockTint())
        .borderRadius(this.tokens().barCorner)
        .border({ width: 1, color: this.tokens().floatBarBorder })
        .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
      }
      .width('100%')

      Row({ space: 4 }) {
        this.WritingButtons()
        this.DockButton('boardTools', t('board.dock.tools'), '⋯', false, WindowsGlyph.Tools)
        Scroll() {
          Row({ space: 3 }) {
            this.DockButton('boardZoomOut', t('modules.infinite.command.zoomOut'), '−', false, WindowsGlyph.ZoomOut)
            Text(Math.round(this.zoom * 100) + '%')
              .fontSize(11)
              .fontColor(this.tokens().textPrimary)
              .width(40)
              .height(44)
              .maxLines(1)
              .textAlign(TextAlign.Center)
            this.DockButton('boardZoomIn', t('modules.infinite.command.zoomIn'), '+', false, WindowsGlyph.ZoomIn)
            this.BoardEditButtons()
            this.DockButton('boardFormula', t('app.assistant.formulaLabel'), '∑', false)
            this.DockButton('insertImage', t('board.toolbar.insertImage'),
              t('board.toolbar.insertImage').substring(0, 1), false, WindowsGlyph.InsertMedia)
            this.DockButton('insertVideo', t('board.file.insertVideo'),
              t('board.file.insertVideo').substring(0, 1), false, WindowsGlyph.Video)
            this.DockButton('open', t('board.more.open'), t('board.more.open').substring(0, 1),
              false, WindowsGlyph.OpenStrokes)
          }
        }
        .layoutWeight(1)
        .height(58)
        .scrollable(ScrollDirection.Horizontal)
        .scrollBar(BarState.Off)
      }
      .width('100%')
    }
    .padding(4)
    .width('96%')
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  @Builder
  DesktopDock() {
    Column({ space: 4 * this.scaleFactor() }) {
      Row({ space: 8 * this.scaleFactor() }) {
        this.PageButtons()
        this.WritingButtons()
        this.BoardEditButtons()
      }
      .width('100%')

      Row({ space: 8 * this.scaleFactor() }) {
        this.ViewButtons()
        this.FileButtons()
      }
      .width('100%')
    }
    .padding(4 * this.scaleFactor())
    .constraintSize({ maxWidth: '96%' })
    .backgroundColor(this.dockTint())
    .borderRadius(this.tokens().barCorner)
    .border({ width: 1, color: this.tokens().floatBarBorder })
    .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
  }

  build() {
    if (this.tablet) {
      this.TabletDock()
    } else if (this.desktop) {
      this.DesktopDock()
    } else {
      Row({ space: 8 * this.scaleFactor() }) {
        this.PageButtons()
        this.WritingButtons()
        this.BoardEditButtons()
        this.FileButtons()
      }
      .padding(4 * this.scaleFactor())
      .constraintSize({ maxWidth: '96%' })
      .backgroundColor(this.dockTint())
      .borderRadius(this.tokens().barCorner)
      .border({ width: 1, color: this.tokens().floatBarBorder })
      .backdropBlur(this.materialBlur ? this.glassRadius() : 0)
    }
  }
}
