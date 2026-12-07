import { promptAction } from '@kit.ArkUI';
import { t } from '@inkcanvas/core';
import { IconGlyph, INK_ICON_REGULAR, WindowsGlyph } from '@inkcanvas/controls';
import { is2in1, supportsSymbolGlyph } from '@inkcanvas/platform';
import { desktopToolbar, DESKTOP_TOOLBAR_TOOL, DESKTOP_TOOLBAR_MAIN_VISIBLE,
  DESKTOP_INK_MODE, DESKTOP_FOLLOW_STATUS, DESKTOP_DOT_HINT } from '../entryability/DesktopToolbar';
import { registerInkIconFonts } from './InkIconFonts';

@Entry
@Component
struct DesktopToolbarPage {
  @StorageLink(DESKTOP_TOOLBAR_TOOL) selected: string = 'pen';
  @StorageLink(DESKTOP_TOOLBAR_MAIN_VISIBLE) mainVisible: boolean = false;
  @StorageLink(DESKTOP_INK_MODE) inkMode: string = 'mouse';
  @StorageProp(DESKTOP_FOLLOW_STATUS) followStatus: string = '';
  @StorageProp(DESKTOP_DOT_HINT) dotHint: boolean = false;
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @State iconFontReady: boolean = false;
  private symbolIcons: boolean = supportsSymbolGlyph();

  aboutToAppear(): void {
    this.iconFontReady = registerInkIconFonts(this.getUIContext());
  }

  private short(key: string): string {
    return t(key).substring(0, 1);
  }

  @Builder
  Command(label: string, id: string, symbol: string, fallback: string, codepoint: number = 0) {
    Stack() {
      IconGlyph({ symbol: symbol, fallback: fallback, size: 18, color: '#F2FFFFFF',
        enabled: this.symbolIcons, useIconFont: this.iconFontReady, regular: this.regularIcons,
        fluentCodepoint: codepoint })
    }
      .width(is2in1() ? 36 : 44).height(is2in1() ? 34 : 44)
      .backgroundColor(id === 'undoDots' ? '#FF875116' :
        ((is2in1() ? this.inkMode : this.selected) === id ? '#FF2D6B8A' : Color.Transparent))
      .borderRadius(7).accessibilityText(label).bindTips(label)
      .onClick(() => {
        if (id === 'rejoin') {
          desktopToolbar.rejoin().catch(() => promptAction.showToast({
            message: t('app.desktopToolbar.rejoinFailed')
          }));
          return;
        }
        desktopToolbar.activate(id).catch(() => promptAction.showToast({
          message: id === 'pen' || id === 'eraser'
            ? t('app.desktopToolbar.openAnnotationFailed')
            : t('app.desktopToolbar.switchWindowFailed')
        }));
      })
  }

  build() {
    Row({ space: 4 }) {
      Text('⠿').fontSize(21).fontColor('#C4CAD6').width(32).height(is2in1() ? 34 : 44).textAlign(TextAlign.Center)
        .accessibilityText(t('app.desktopToolbar.dragTooltip')).bindTips(t('app.desktopToolbar.dragTooltip')).onTouch((event: TouchEvent) => {
          if (!is2in1() && event.type === TouchType.Down) desktopToolbar.move();
        })
        .gesture(PanGesture({ distance: 3 })
          .onActionStart((event: GestureEvent) => {
            const finger = event.fingerList[0];
            if (is2in1() && finger !== undefined) desktopToolbar.beginDesktopDrag(finger.displayX, finger.displayY);
          })
          .onActionUpdate((event: GestureEvent) => {
            const finger = event.fingerList[0];
            if (is2in1() && finger !== undefined) desktopToolbar.updateDesktopDrag(finger.displayX, finger.displayY);
          })
          .onActionEnd((event: GestureEvent) => {
            const finger = event.fingerList[0];
            if (is2in1() && finger !== undefined) desktopToolbar.updateDesktopDrag(finger.displayX, finger.displayY);
          }))
      if (is2in1()) {
        this.Command(this.dotHint ? t('app.desktopToolbar.backToMouseUndo') : t('app.desktopToolbar.mouseMode'),
          this.dotHint ? 'undoDots' : 'mouse', 'mouse',
          this.short(this.dotHint ? 'app.desktopToolbar.backToMouseUndo' : 'app.desktopToolbar.mouseMode'),
          WindowsGlyph.Cursor)
      }
      this.Command(is2in1() ? t('app.desktopToolbar.screenPen') : t('app.desktopToolbar.pen'),
        'pen', 'pencil_tip',
        this.short(is2in1() ? 'app.desktopToolbar.screenPen' : 'app.desktopToolbar.pen'), WindowsGlyph.PenWpf)
      this.Command(t('floatingBar.eraser.label'), 'eraser', 'eraser_line', this.short('floatingBar.eraser.label'), WindowsGlyph.Eraser)
      this.Command(t('floatingBar.more.laser'), 'laser', 'flashlight', this.short('floatingBar.more.laser'))
      this.Command(t('floatingBar.undo.label'), 'undo', 'undo', '↶', WindowsGlyph.Undo)
      this.Command(t('floatingBar.redo.label'), 'redo', 'redo', '↷', WindowsGlyph.Redo)
      if (is2in1()) {
        this.Command(t('board.toolbar.clear'), 'clear', 'trash', this.short('board.toolbar.clear'), WindowsGlyph.Delete)
        this.Command(t('app.desktopToolbar.screenCapture'), 'screen', 'camera',
          this.short('app.desktopToolbar.screenCapture'), WindowsGlyph.Camera)
        this.Command(this.followStatus || t('app.desktopToolbar.followWindow'), 'follow', 'link',
          this.short('app.desktopToolbar.followWindow'))
        this.Command(t('app.module.mcp'), 'mcp', 'wrench_and_screwdriver', 'MCP', WindowsGlyph.Agent)
      }
      this.Command(t('app.module.library'), 'library', 'folder', this.short('app.module.library'), WindowsGlyph.SlideList)
      if (is2in1() && this.mainVisible) {
        this.Command(t('app.desktopToolbar.hideCanvas'), 'hide', 'caption_minimize', '−')
      } else {
        this.Command(t('app.desktopToolbar.mainWindow'), 'main', 'window', this.short('app.desktopToolbar.mainWindow'))
      }
      this.Command(t('app.desktopToolbar.moreTools'), 'tools', 'wrench_and_screwdriver',
        this.short('app.desktopToolbar.moreTools'), WindowsGlyph.Tools)
      this.Command(t('app.desktopToolbar.recallToolbar'), 'rejoin', 'arrow_left_to_line',
        this.short('app.desktopToolbar.recallToolbar'), WindowsGlyph.FoldWpf)
    }
    .width('100%').height('100%').padding({ left: 5, right: 5 })
    .alignItems(VerticalAlign.Center).justifyContent(FlexAlign.Center).backgroundColor('#FF232327')
  }
}
