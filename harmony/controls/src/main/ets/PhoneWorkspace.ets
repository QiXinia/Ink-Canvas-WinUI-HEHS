import { ERASER_DIAMETERS, t, documentPageIndex } from '@inkcanvas/core';
import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { SelectionRegionIcon, selectionToolLabel } from './SelectionRegionIcon';
import { WindowsGlyph } from './WindowsGlyphs';
import { ShapeSymbol } from './ShapePicker';
import { themeTokens } from './ThemeTokens';
import { BoardPageTile } from './BoardPageTile';
import type { BoardPreview } from './BoardPreview';
import { MobileSizing } from './MobileSizing';
import { boardDockLayout, mobileBoardLaunchers, mobileLayout, mobileMoreColumns, mobileMorePriority, mobileMoreRows, mobilePages, MobileLayout, mobileToolSection,
  phoneNavigation, PhoneNavigation } from './MobileLayout';
import { isInkEditingCommand } from './FloatingBarCatalog';

class PhoneTool {
  id: string;
  text: string;
  glyph: number;
  enabled: boolean;

  constructor(id: string, text: string, glyph: number, enabled: boolean = true) {
    this.id = id;
    this.text = text;
    this.glyph = glyph;
    this.enabled = enabled;
  }
}

@Component
export struct PhoneWorkspace {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop showToolbarLabels: boolean = false;
  @Prop showEraserButton: boolean = true;
  @Prop colorfulToolbar: boolean = false;
  @Prop widthVp: number = 360;
  @Prop heightVp: number = 760;
  @Prop uiScale: number = 1;
  @Prop folded: boolean = false;
  @Prop fullscreen: boolean = false;
  @Prop startScreen: boolean = false;
  @Prop writingBar: boolean = false;
  @Prop writingTop: number = 0;
  @Prop eraserDiameter: number = 90;
  @Prop inkWashSelected: boolean = false;
  @Prop speedEraser: boolean = false;
  @Prop fingerPan: boolean = false;
  @State private sliderDiameter: number = 0;
  @Prop shapeKind: number = -1;
  @Prop polygonCount: number = 5;
  @Prop shapeSticky: boolean = false;
  onOptions: (id: string) => void = () => {};
  onDiameter: (value: number) => void = () => {};
  onSpeed: (value: boolean) => void = () => {};
  @Prop singleCover: boolean = true;
  @Prop wideGutter: boolean = false;
  @State pageInput: string = '';
  @Prop selected: string = 'pen';
  @Prop lassoSelection: boolean = false;
  @Prop allowInkCommands: boolean = true;
  @Prop allowShare: boolean = true;
  @Prop physicsLabAvailable: boolean = false;
  @Prop unavailableTools: string[] = [];
  @Prop canUndo: boolean = false;
  @Prop canRedo: boolean = false;
  @Prop canClear: boolean = false;
  @Prop mode: string = 'board';
  @Prop kind: string = '';
  @Prop busy: boolean = false;
  @Prop @Watch('onSheetChanged') sheet: string = '';
  @Prop canGoUp: boolean = false;
  @State private moreGroup: string = 'quick';
  @State private previewGroup: number = -1;
  private readonly menuScroller: Scroller = new Scroller();
  @Prop page: number = 0;
  @Prop count: number = 1;
  @Prop layer: number = 0;
  @Prop layerCount: number = 1;
  @Prop layerHasInk: boolean = false;
  @Prop sideBoard: boolean = false;
  @Prop boardZoom: number = 1;
  @Prop paperName: string = 'Black';
  @Prop paperSpacing: number = 40;
  paperColor: (name: string) => string = (_name: string) => '#FFFFFFFF';
  @Prop nextAnimation: boolean = false;
  @Prop hasMedia: boolean = false;
  @Prop hasNotes: boolean = false;
  @Prop searchOpen: boolean = false;
  @Prop reading: number = 0;
  @Prop selectedInk: string = '#FF0078D4';
  @Prop hasSelection: boolean = false;
  @Prop desktopTools: boolean = false;
  @Prop extendedDesktopTools: boolean = false;
  @Prop diagnosticsOpen: boolean = false;
  preview: (index: number, width: number, height: number) => BoardPreview =
    (index: number, _width: number, _height: number): BoardPreview =>
      ({ name: (index + 1).toString(), paper: '#FFFFFFFF', paths: [], items: [] });
  onCommand: (id: string) => void = () => {};

  private onSheetChanged(): void {
    if (!this.sheet) this.moreGroup = 'quick';
    this.previewGroup = -1;
    this.pageInput = '';
  }

  private layout(): MobileLayout {
    return mobileLayout(this.widthVp, this.heightVp, this.mode, this.kind === 'pdf', this.allowInkCommands, this.showEraserButton);
  }

  private toolbarGradient(): LinearGradientOptions {
    const surface = themeTokens(this.dark).surface;
    if (!this.colorfulToolbar) return { angle: 135, colors: [[surface, 0], [surface, 1]] };
    return this.dark ? { angle: 135, colors: [['#FF283D58', 0], ['#FF24433E', 1]] } :
      { angle: 135, colors: [['#FFDAEAFF', 0], ['#FFE1F5E8', 1]] };
  }

  private isWord(): boolean { return this.kind === 'docx' || this.kind === 'doc'; }

  private commandEnabled(id: string, enabled: boolean): boolean {
    if (id === 'dismiss' || id === 'back') return true;
    if (id === 'undo' && !this.canUndo || id === 'redo' && !this.canRedo) return false;
    if ((id === 'clearPage' || id === 'clear') && !this.canClear) return false;
    if (id === 'clonePage' && !this.hasSelection) return false;
    if (id === 'shareCanvas' && !this.allowShare) return false;
    if (id === 'pagePrev' && this.page === 0 || id === 'pageNext' && this.page + 1 >= this.count && !this.nextAnimation) return false;
    if (id === 'pageAdd' && this.count >= 99 || id === 'layerAdd' && this.layerCount >= 64) return false;
    if (id === 'layerDelete' && this.layerCount <= 1 || id === 'layerClear' && !this.layerHasInk) return false;
    if (id === 'layerPrev' && this.layer === 0 || id === 'layerNext' && this.layer + 1 >= this.layerCount) return false;
    return enabled && !this.busy && (this.allowInkCommands || !isInkEditingCommand(id));
  }

  private active(id: string): boolean {
    if (id === 'fingerPan') return this.fingerPan;
    if (id === 'inkWash') return this.inkWashSelected;
    if (id === 'eraser') return this.selected.startsWith('eraser');
    if (id === 'more') return this.sheet === 'more';
    if (id === 'search') return this.searchOpen;
    return this.selected === id;
  }

  private primary(): PhoneTool[] {
    const out: PhoneTool[] = [];
    const slots = this.layout().tools;
    for (const key of slots) {
      if (key === 'pen') {
        if (this.selected === 'highlighter' && !slots.includes('highlighter')) {
          out.push(new PhoneTool('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf));
        } else {
          out.push(new PhoneTool(key, t(this.inkWashSelected ? 'settings.writing.section.inkWash' : 'app.toolHint.pen'),
            WindowsGlyph.PenWpf));
        }
      }
      if (key === 'eraser') out.push(new PhoneTool(key, t('board.toolbar.eraser'), WindowsGlyph.Eraser));
      if (key === 'select') out.push(new PhoneTool(key, t('board.toolbar.select'), WindowsGlyph.SelectWpf));
      if (key === 'undo') out.push(new PhoneTool(key, t('board.toolbar.undo'), WindowsGlyph.Undo));
      if (key === 'redo') out.push(new PhoneTool(key, t('board.toolbar.redo'), WindowsGlyph.Redo));
      if (key === 'shapes') out.push(new PhoneTool(key, t('board.toolbar.shape'), WindowsGlyph.ShapesWpf));
      if (key === 'highlighter') out.push(new PhoneTool(key, t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf));
      if (key === 'more') out.push(new PhoneTool(key, t('board.toolbar.more'), WindowsGlyph.More));
      if (key === 'paperScan') out.push(this.unavailableTools.includes('visualizer') ?
        new PhoneTool('paperScan', t('app.scan.title'), WindowsGlyph.Camera) :
        new PhoneTool('visualizer', t('modules.other.visualizer.module.name'), WindowsGlyph.Video));
      if (key === 'search') out.push(new PhoneTool(key, t('modules.pdf.sidebar.tabSearch'), WindowsGlyph.Search));
      if (key === 'mouse') out.push(new PhoneTool(key, t('modules.infinite.command.pan'), WindowsGlyph.Hand));
      if (key === 'reading') out.push(this.readingItem());
      if (key === 'zoomIn') out.push(new PhoneTool(key, t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn));
      if (key === 'zoomOut') out.push(new PhoneTool(key, t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut));
      if (key === 'fitPage') out.push(new PhoneTool(key, t('app.courseware.fitPage'), WindowsGlyph.FitPage));
      if (key === 'text') out.push(new PhoneTool(key, t('app.courseware.textPreview'), WindowsGlyph.SlideList));
    }
    return out;
  }

  private sections(): PhoneTool[] {
    if (this.sheet === 'documentPages' || this.sheet === 'layers' || this.sheet === 'paper') return [];
    if (this.sheet === 'presentation') {
      const commands: PhoneTool[] = [
        new PhoneTool('slides', t('board.pageNavigator.overview'), WindowsGlyph.SlideList),
        new PhoneTool('text', t('app.courseware.textPreview'), WindowsGlyph.Document),
        new PhoneTool('zoomOut', t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut),
        new PhoneTool('zoomIn', t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn),
        new PhoneTool('fitPage', t('app.courseware.fitPage'), WindowsGlyph.FitPage),
        new PhoneTool('explain', t('app.courseware.assistant'), WindowsGlyph.Agent)
      ];
      if (this.widthVp < 600) {
        commands.push(new PhoneTool('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand),
          new PhoneTool('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf),
          new PhoneTool('undo', t('board.toolbar.undo'), WindowsGlyph.Undo),
          new PhoneTool('redo', t('board.toolbar.redo'), WindowsGlyph.Redo));
      }
      if (this.hasNotes) commands.push(new PhoneTool('notes', t('app.courseware.notes'), WindowsGlyph.GuideWpf));
      if (this.hasMedia) commands.push(new PhoneTool('media', t('app.courseware.embeddedMedia'), WindowsGlyph.Video));
      if (this.isWord()) commands.push(new PhoneTool('editWord', t('app.courseware.editBody'), WindowsGlyph.PenWpf));
      commands.push(new PhoneTool('pdfOrganizer', t('modules.pdf.toolbar.importToBoard'), WindowsGlyph.BoardWpf),
        new PhoneTool('saveAnnotatedPdf', t('app.menu.saveAnnotatedPdf'), WindowsGlyph.SaveStrokes),
        new PhoneTool('fullscreen', t('app.courseware.exitPresentation'), WindowsGlyph.ExitBoard));
      return commands;
    }
    if (this.sheet === 'files') {
      return [
        new PhoneTool('courseware', t('app.menu.openCourseware'), WindowsGlyph.Document),
        new PhoneTool('boardLibrary', t('app.module.library'), WindowsGlyph.Library),
        new PhoneTool('openBoard', t('board.file.openBoard'), WindowsGlyph.OpenStrokes),
        new PhoneTool('saveBoard', t('app.menu.saveBoard'), WindowsGlyph.SaveStrokes),
        new PhoneTool('saveEnb', t('dialogs.common.export') + ' ENB…', WindowsGlyph.SaveStrokes),
        new PhoneTool('exportBoardPdf', t('dialogs.common.export') + ' PDF…', WindowsGlyph.Pdf),
        new PhoneTool('exportBoardPng', t('modules.infinite.command.exportContentPng'), WindowsGlyph.InsertMedia),
        new PhoneTool('openBoardPage', t('app.menu.openPage'), WindowsGlyph.AddPage),
        new PhoneTool('saveBoardPage', t('app.menu.savePage'), WindowsGlyph.SaveStrokes),
        new PhoneTool('saveUink', t('app.menu.saveUink'), WindowsGlyph.SaveStrokes),
        new PhoneTool('insertImage', t('board.more.insertImage'), WindowsGlyph.InsertMedia),
        new PhoneTool('insertPdf', t('board.file.insertPdf'), WindowsGlyph.Pdf),
        new PhoneTool('insertVideo', t('board.file.insertVideo'), WindowsGlyph.Play)
      ];
    }
    if (this.sheet === 'eraser') {
      const modes: PhoneTool[] = [
        new PhoneTool('eraserCircle', t('controls.eraserPalette.area'), WindowsGlyph.EraserOverlayCircle),
        new PhoneTool('eraserStroke', t('controls.eraserPalette.wholeStroke'), WindowsGlyph.EraserOverlayStroke)
      ];
      if (this.mode === 'board') modes.push(new PhoneTool('eraserLasso', t('controls.eraserPalette.lasso'), WindowsGlyph.Eraser));
      return modes;
    }
    if (this.sheet === 'pages') {
      const pages: PhoneTool[] = [
        new PhoneTool('pageAdd', t('board.toolbar.addPage'), WindowsGlyph.AddPage, this.count < 99),
        new PhoneTool('duplicatePage', t('board.pageNavigator.duplicatePage'), WindowsGlyph.SlideList, this.count < 99)
      ];
      if (this.count > 1) {
        pages.push(new PhoneTool('pageMoveUp', t('controls.pdfOrganizer.moveUp'), WindowsGlyph.PageLeft, this.page > 0));
        pages.push(new PhoneTool('pageMoveDown', t('controls.pdfOrganizer.moveDown'), WindowsGlyph.PageRight, this.page + 1 < this.count));
      }
      pages.push(new PhoneTool('paper', t('board.more.canvasPaper'), WindowsGlyph.ColorBackground));
      pages.push(new PhoneTool('layers', t('app.module.inkLayers'), WindowsGlyph.MapLayers));
      if (this.hasSelection) pages.push(new PhoneTool('clonePage', t('app.board.cloneToNewPage'), WindowsGlyph.InsertMedia, this.count < 99));
      if (this.canClear) pages.push(new PhoneTool('fitContent', t('app.courseware.fitPage'), WindowsGlyph.FitPage));
      if (this.canClear) pages.push(new PhoneTool('clearPage', t('app.board.clearPage'), WindowsGlyph.Eraser));
      if (this.count > 1) pages.push(new PhoneTool('pageRemove', t('board.page.deleteTitle'), WindowsGlyph.Delete));
      return pages;
    }
    const tools: PhoneTool[] = [];
    tools.push(new PhoneTool('watchCloudPresentation', t('app.presentation.cloudWatch'), WindowsGlyph.PlayCircle));
    tools.push(new PhoneTool('publishCloudScreen', t('app.presentation.cloudPublish'), WindowsGlyph.Share));
    const shown = this.layout().compact ? this.primary().map((item: PhoneTool): string => item.id) :
      ['pen', 'highlighter', 'shapes', 'undo', 'redo', 'select', 'mouse'];
    if (this.writingBar && this.mode === 'board') {
      if (this.widthVp >= 1100) shown.push('insertImage', 'laser');
    } else if (!this.layout().compact && this.mode === 'board' && !this.folded) {
      const capacity = boardDockLayout(this.widthVp, this.uiScale).capacity;
      shown.push('insertImage');
      if (capacity >= 13) shown.push('boardFormula');
      if (capacity >= 14) shown.push('laser');
      if (capacity >= 16) shown.push('insertVideo');
    }
    if (this.writingBar && this.widthVp >= 1330) shown.push('fingerPan');
    if (this.writingBar && this.widthVp >= 1280) shown.push('clearPage', 'clear');
    if (this.writingBar && this.mode === 'courseware' && this.widthVp >= 1160) shown.push('board', 'laser');
    if (this.allowInkCommands && this.mode !== 'annotate') {
      tools.push(new PhoneTool('fingerPan', t('board.more.oneFingerPan'), WindowsGlyph.Gesture));
    }
    if (this.hasSelection) tools.push(new PhoneTool('assistantSelection', t('controls.assistant.status.capturing'), WindowsGlyph.Agent));
    if (!shown.includes('pen')) tools.push(new PhoneTool('pen', t('app.toolHint.pen'), WindowsGlyph.PenWpf));
    if (this.allowInkCommands) {
      tools.push(new PhoneTool('inkWash', t('settings.writing.section.inkWash'), WindowsGlyph.PenWpf));
    }
    if (!shown.includes('undo')) tools.push(new PhoneTool('undo', t('board.toolbar.undo'), WindowsGlyph.Undo));
    if (this.mode === 'courseware') {
      if (this.kind === 'pdf') {
        tools.push(new PhoneTool('pdfOrganizer', t('modules.pdf.organizer.title'), WindowsGlyph.SlideList));
        tools.push(new PhoneTool('saveAnnotatedPdf', t('app.menu.saveAnnotatedPdf'), WindowsGlyph.SaveStrokes));
        tools.push(new PhoneTool('search', t('modules.pdf.sidebar.tabSearch'), WindowsGlyph.Search));
        tools.push(this.readingItem());
        tools.push(new PhoneTool('zoomOut', t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut));
        tools.push(new PhoneTool('zoomIn', t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn));
        tools.push(new PhoneTool('fitPage', t('app.courseware.fitPage'), WindowsGlyph.FitPage));
        if (this.reading === 2) {
          tools.push(new PhoneTool('cover', this.singleCover ? t('app.courseware.spreadCover') : t('app.courseware.singleCover'), WindowsGlyph.BoardWpf));
          tools.push(new PhoneTool('gutter', this.wideGutter ? t('app.courseware.narrowGutter') : t('app.courseware.wideGutter'), WindowsGlyph.LRSwitch));
        }
      } else {
        tools.push(new PhoneTool('saveAnnotatedPdf', t('app.menu.saveAnnotatedPdf'), WindowsGlyph.SaveStrokes));
        tools.push(new PhoneTool('pdfOrganizer', t('modules.pdf.toolbar.importToBoard'), WindowsGlyph.BoardWpf));
        tools.push(new PhoneTool('text', t('app.courseware.textPreview'), WindowsGlyph.SlideList));
        if (this.isWord()) {
          tools.push(new PhoneTool('slides', t('board.pageNavigator.overview'), WindowsGlyph.SlideList));
          tools.push(new PhoneTool('editWord', t('app.courseware.editBody'), WindowsGlyph.PenWpf));
          tools.push(new PhoneTool('saveWord', t('app.courseware.saveAsDocx'), WindowsGlyph.SaveStrokes));
          tools.push(new PhoneTool('wordOriginal', t('app.courseware.systemPreview'), WindowsGlyph.OpenStrokes));
        } else {
          tools.push(new PhoneTool('slides', t('app.office.slidePanel.title'), WindowsGlyph.SlideList));
          if (this.hasNotes) tools.push(new PhoneTool('notes', t('app.courseware.notes'), WindowsGlyph.GuideWpf));
          if (this.hasMedia) tools.push(new PhoneTool('media', t('app.courseware.embeddedMedia'), WindowsGlyph.Video));
        }
        tools.push(new PhoneTool('fullscreen', t('board.more.fullscreen'), WindowsGlyph.FitPage));
        tools.push(new PhoneTool('fitPage', t('app.courseware.fitPage'), WindowsGlyph.FitPage));
      }
      tools.push(new PhoneTool('explain', t('app.courseware.assistant'), WindowsGlyph.Agent));
      tools.push(new PhoneTool('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf));
      tools.push(new PhoneTool('pptExit', t('dialogs.common.close'), WindowsGlyph.Close));
    } else {
      if (this.mode !== 'board') tools.push(new PhoneTool('courseware', t('app.menu.openCourseware'), WindowsGlyph.Pdf));
      tools.push(new PhoneTool('paperScan', t('modules.other.visualizer.toolbar.capture'), WindowsGlyph.Camera));
      tools.push(new PhoneTool('visualizer', t('modules.other.visualizer.module.name'), WindowsGlyph.Video));
      if (this.physicsLabAvailable && this.mode !== 'board') {
        tools.push(new PhoneTool('physicsLab', t('app.presentation.labTitle'), WindowsGlyph.TimerWpf));
      }
      if (this.mode === 'board') {
        tools.push(new PhoneTool('boardFormula', t('board.aiCard.latexLabel'), WindowsGlyph.Formula));
        tools.push(new PhoneTool('insertImage', t('board.more.insertImage'), WindowsGlyph.InsertMedia));
        tools.push(new PhoneTool('insertPdf', t('board.file.insertPdf'), WindowsGlyph.Pdf));
        tools.push(new PhoneTool('insertVideo', t('board.file.insertVideo'), WindowsGlyph.Play));
        tools.push(new PhoneTool('files', t('board.more.file'), WindowsGlyph.OpenStrokes));
        tools.push(new PhoneTool('layers', t('app.module.inkLayers'), WindowsGlyph.MapLayers));
        tools.push(new PhoneTool('pages', t('board.more.pageManagement'), WindowsGlyph.SlideList));
        tools.push(new PhoneTool('paper', t('board.more.canvasPaper'), WindowsGlyph.ColorBackground));
        tools.push(new PhoneTool('boardSide', this.sideBoard ? t('app.menu.backToMainBoard') : t('app.menu.editSideBoard'), WindowsGlyph.BoardWpf));
        tools.push(new PhoneTool('boardNavigator', t('board.more.minimap'), WindowsGlyph.ZoomOut));
        tools.push(new PhoneTool('fitContent', t('modules.infinite.command.fitContent'), WindowsGlyph.FitPage));
        tools.push(new PhoneTool('inkCast', t('settings.classroom.inkCast.section'), WindowsGlyph.LRSwitch));
        for (const id of mobileBoardLaunchers(this.mode, this.unavailableTools, this.physicsLabAvailable)) {
          tools.push(id === 'geometryConstruction' ? new PhoneTool(id, t('app.construction.title'), WindowsGlyph.ShapesWpf) :
            new PhoneTool(id, t('app.presentation.labTitle'), WindowsGlyph.TimerWpf));
        }
      } else {
        tools.push(new PhoneTool('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf));
      }
    }
    tools.push(new PhoneTool('shareCanvas', t('app.mobile.shareImage'), WindowsGlyph.Share));
    tools.push(new PhoneTool('aiLibrary', t('app.menu.aiLibrary'), WindowsGlyph.Agent));
    tools.push(new PhoneTool('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf));
    tools.push(new PhoneTool('laser', t('app.menu.laser'), WindowsGlyph.Laser));
    tools.push(new PhoneTool('shapes', t('board.toolbar.shape'), WindowsGlyph.ShapesWpf));
    tools.push(new PhoneTool('select', t('board.toolbar.select'), WindowsGlyph.SelectWpf));
    tools.push(new PhoneTool('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand));
    tools.push(new PhoneTool('eraserOptions', t('board.toolbar.eraser'), WindowsGlyph.Eraser));
    tools.push(new PhoneTool('redo', t('board.toolbar.redo'), WindowsGlyph.Redo));
    tools.push(new PhoneTool('pptWps', t('app.menu.openInOffice'), WindowsGlyph.Document));
    tools.push(new PhoneTool('boardCloud', t('app.module.cloudSync'), WindowsGlyph.Library));
    tools.push(new PhoneTool('toolPresets', t('app.module.toolProfiles'), WindowsGlyph.PenWpf));
    tools.push(new PhoneTool('replay', t('app.menu.replay'), WindowsGlyph.ReplayWpf));
    tools.push(new PhoneTool('formulaPlot', t('app.menu.formulaPlot'), WindowsGlyph.ShapesWpf));
    tools.push(new PhoneTool('countdown', t('app.menu.countdown'), WindowsGlyph.TimerWpf));
    tools.push(new PhoneTool('lottery', t('app.lottery.title'), WindowsGlyph.Agent));
    tools.push(new PhoneTool('scoreboard', t('app.classroom.scoreboard'), WindowsGlyph.SlideList));
    tools.push(new PhoneTool('calculator', t('app.classroom.calculator'), WindowsGlyph.Calculator));
    tools.push(new PhoneTool('aiCapture', t('app.menu.aiCapture'), WindowsGlyph.Assistant));
    tools.push(new PhoneTool('aiCaptureFormula', t('app.menu.aiCaptureFormula'), WindowsGlyph.Assistant));
    tools.push(new PhoneTool('aiNotes', t('app.menu.aiNotes'), WindowsGlyph.GuideWpf));
    tools.push(new PhoneTool('aiSnap', t('app.menu.aiSnap'), WindowsGlyph.ShapesWpf));
    tools.push(new PhoneTool('screenshot', t('app.menu.screenshot'), WindowsGlyph.Camera));
    tools.push(new PhoneTool('desmos', 'Desmos', WindowsGlyph.Calculator));
    tools.push(new PhoneTool('guide', t('app.menu.guide'), WindowsGlyph.GuideWpf));
    tools.push(new PhoneTool('update', t('settings.common.checkUpdate'), WindowsGlyph.Add));
    tools.push(new PhoneTool('changelog', t('settings.about.changelog.title'), WindowsGlyph.Document));
    tools.push(new PhoneTool('renderHud', t(this.diagnosticsOpen ? 'app.menu.closeRenderDiagnostics' :
      'app.menu.renderDiagnostics'), WindowsGlyph.Settings));
    if (this.desktopTools) {
      tools.push(new PhoneTool('detachDesktopToolbar', t(this.extendedDesktopTools ? 'app.menu.detachDesktopToolbar' :
        'app.menu.detachFloatingToolbar'), WindowsGlyph.LRSwitch));
    }
    if (this.extendedDesktopTools) {
      tools.push(new PhoneTool('desktopScreenCapture', t('app.menu.desktopScreenCapture'), WindowsGlyph.Camera));
      tools.push(new PhoneTool('follow', t('app.menu.followWindow'), WindowsGlyph.Cursor));
      tools.push(new PhoneTool('desktopWebAnnotation', t('settings.classroom.webAnnotation.title'), WindowsGlyph.Document));
      tools.push(new PhoneTool('desktopMcp', t('app.module.mcp'), WindowsGlyph.Agent));
    }
    if (this.layout().compact) tools.push(new PhoneTool('toggleCollapse', t('board.toolbar.collapse'), WindowsGlyph.FoldWpf));
    if (this.mode === 'board' && !this.sideBoard) tools.push(new PhoneTool('exit', t('board.dock.exitBoard'), WindowsGlyph.ExitBoard));
    if (this.mode === 'annotate') tools.push(new PhoneTool('fingerMode', t('floatingBar.fingerMode.label'), WindowsGlyph.Gesture));
    if (this.mode !== 'board') tools.push(new PhoneTool('clear', t('floatingBar.clear.label'), WindowsGlyph.Delete));
    else if (this.writingBar || this.layout().compact) {
      tools.push(new PhoneTool('clearPage', t('app.board.clearPage'), WindowsGlyph.Delete));
    }
    const priority = this.mode === 'board' ? mobileMorePriority(tools.map((item: PhoneTool): string => item.id)) : [];
    return tools.filter((tool: PhoneTool) => !this.unavailableTools.includes(tool.id) && (this.allowInkCommands || !isInkEditingCommand(tool.id)) &&
      (this.allowShare || (tool.id !== 'shareCanvas' && tool.id !== 'screenshot')) &&
      (!shown.includes(tool.id) || priority.includes(tool.id)));
  }

  private readingItem(): PhoneTool {
    return new PhoneTool('reading', this.reading === 0 ? t('app.courseware.pdfMode.singleContinuous') :
      this.reading === 1 ? t('app.courseware.pdfMode.spreadContinuous') : t('app.courseware.pdfMode.single'), WindowsGlyph.Pdf);
  }

  @Builder
  private Glyph(code: number, active: boolean = false) {
    ToolbarGlyph({ codepoint: code, iconSize: 22,
      color: active ? (this.dark ? '#FF8BC8FF' : '#FF005CA9') : themeTokens(this.dark).textPrimary,
      regular: this.regular, useIconFont: this.useIconFont
    })
  }

  @Builder
  private ButtonItem(id: string, label: string, icon: number, enabled: boolean = true, rail: boolean = false) {
    Column({ space: 2 }) {
      if (id === 'select' && this.active(id) && this.lassoSelection) {
        SelectionRegionIcon({ color: themeTokens(this.dark).accent })
      } else if (id === 'shapes' && this.shapeKind >= 0) {
        ShapeSymbol({ kind: this.shapeKind, sides: this.polygonCount, sticky: this.shapeSticky,
          ink: this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
      } else {
        ToolbarGlyph({ codepoint: icon, iconSize: 22, regular: this.regular, useIconFont: this.useIconFont,
          color: this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
      }
      if (this.active(id) && (id === 'pen' || id === 'highlighter')) {
        Row().width(18).height(rail && this.showToolbarLabels ? 3 : 4).backgroundColor(this.selectedInk).borderRadius(2)
          .border({ width: 0.5, color: this.dark ? '#66FFFFFF' : '#44000000' })
      }
      if (rail && this.showToolbarLabels) {
        Text(label).fontSize(10).width('100%').maxLines(1).textAlign(TextAlign.Center)
          .textOverflow({ overflow: TextOverflow.Ellipsis }).padding({ left: 2, right: 2 })
          .fontColor(this.active(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          .accessibilityLevel('no')
      }
    }
    .width(this.layout().button).height(this.layout().button).justifyContent(FlexAlign.Center)
    .backgroundColor(this.active(id) ? (this.dark ? '#FF273E57' : '#FFE4F1FD') : Color.Transparent).borderRadius(7)
    .id(id === 'shapes' ? 'ink-shapes' : 'PhoneWorkspace-' + id)
    .accessibilityText(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label))
    .accessibilitySelected(this.active(id)).bindTips(selectionToolLabel(id === 'select' && this.active(id), this.lassoSelection, label))
    .enabled(this.commandEnabled(id, enabled)).opacity(this.commandEnabled(id, enabled) ? 1 : 0.38)
    .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    .onClick(() => this.onCommand(id))
    .gesture(LongPressGesture({ repeat: false, duration: 420 }).onAction(() => this.onOptions(id)))
  }

  @Builder
  private Rail() {
    if (this.folded) {
      Column() {
        this.ButtonItem('toggleCollapse', t('controls.selectionToolbar.expand'), WindowsGlyph.PenWpf)
      }.padding(5).linearGradient(this.toolbarGradient()).borderRadius(10).shadow(ShadowStyle.OUTER_DEFAULT_SM)
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    } else if (this.layout().side) {
      Column() {
        ForEach(this.primary(), (item: PhoneTool) => {
          this.ButtonItem(item.id, item.text, item.glyph, item.enabled, true)
        }, (item: PhoneTool) => item.id + item.text)
      }.padding(MobileSizing.RAIL_PADDING).linearGradient(this.toolbarGradient())
        .borderRadius(9).border({ width: 0.5, color: this.dark ? '#30FFFFFF' : '#26000000' })
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    } else {
      Row() {
        ForEach(this.primary(), (item: PhoneTool) => {
          this.ButtonItem(item.id, item.text, item.glyph, item.enabled, true)
        }, (item: PhoneTool) => item.id + item.text)
      }.padding(MobileSizing.RAIL_PADDING).linearGradient(this.toolbarGradient())
        .borderRadius(9).border({ width: 0.5, color: this.dark ? '#30FFFFFF' : '#26000000' })
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    }
  }

  private navigationLayout(): PhoneNavigation {
    return phoneNavigation(this.widthVp, this.heightVp, this.mode);
  }

  @Builder
  private Navigation() {
    Row({ space: 1 }) {
      if (this.mode === 'board' || this.mode === 'courseware') {
        this.ButtonItem('navigateBack', t('dialogs.common.back'), WindowsGlyph.Back)
        if (this.navigationLayout().previous) {
          this.ButtonItem('pagePrev', t('board.toolbar.previousPage'), WindowsGlyph.PageLeft)
        }
        Text((this.page + 1) + ' / ' + this.count)
          .fontColor(themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center)
          .fontSize(14).fontWeight(FontWeight.Medium).height(48).width(this.navigationLayout().counter)
          .maxLines(1).minFontSize(10).maxFontSize(14).focusable(true)
          .accessibilityText(t('board.toolbar.pageOverview') + ' ' + (this.page + 1) + ' / ' + this.count)
          .onClick(() => { if (!this.busy) this.onCommand('pages'); })
        if (this.navigationLayout().next) {
          this.ButtonItem('pageNext', this.nextAnimation ? t('app.courseware.nextAnimation') : t('board.toolbar.nextPage'),
            this.nextAnimation ? WindowsGlyph.ReplayWpf : WindowsGlyph.PageRight)
        }
        if (this.mode === 'board' && this.navigationLayout().endAction) {
          this.ButtonItem('pageAdd', t('board.toolbar.addPage'), WindowsGlyph.Add)
        }
      } else {
        this.ButtonItem('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf)
        if (this.navigationLayout().next) {
          this.ButtonItem('courseware', t('app.menu.openCourseware'), WindowsGlyph.Pdf)
        }
        if (this.navigationLayout().previous) {
          this.ButtonItem('settings', t('board.more.settings'), WindowsGlyph.Settings)
        }
      }
      if (this.navigationLayout().open) {
        this.ButtonItem('files', t('board.more.file'), WindowsGlyph.OpenStrokes)
      }
      if (this.navigationLayout().share && this.allowShare) {
        this.ButtonItem('shareCanvas', t('app.mobile.shareImage'), WindowsGlyph.Share)
      }
    }.padding({ left: 5, right: 5, top: 2, bottom: 2 }).backgroundColor(themeTokens(this.dark).surface)
      .borderRadius(9).border({ width: 0.5, color: this.dark ? '#30FFFFFF' : '#26000000' })
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  private tileCount(): number {
    return Math.max(1, Math.min(this.count, this.widthVp >= 450 ? 3 : this.widthVp >= 265 ? 2 : 1));
  }

  private tileWidth(): number {
    const columns = this.tileCount();
    const room = Math.min(this.widthVp, 540) - 28 - (columns - 1) * 8;
    return Math.min(this.count === 1 ? 204 : 152, Math.max(48, Math.floor(room / columns) - 16));
  }

  private tileHeight(): number {
    return this.heightVp < 400 ? 58 : 88;
  }

  private group(): number {
    const group = this.previewGroup < 0 ? Math.floor(this.page / this.tileCount()) : this.previewGroup;
    return Math.max(0, Math.min(Math.ceil(this.count / this.tileCount()) - 1, group));
  }

  private previewIndices(): number[] {
    const start = this.group() * this.tileCount();
    return mobilePages(this.count).slice(start, start + this.tileCount());
  }

  @Builder
  private GroupArrow(forward: boolean, enabled: boolean) {
    Button({ type: ButtonType.Normal }) {
      this.Glyph(forward ? WindowsGlyph.PageRight : WindowsGlyph.PageLeft)
    }.width(48).height(44).enabled(enabled).opacity(enabled ? 1 : 0.35)
    .accessibilityText(forward ? t('board.toolbar.nextPage') : t('board.toolbar.previousPage'))
    .backgroundColor(Color.Transparent).borderRadius(7)
    .onClick(() => { this.previewGroup = this.group() + (forward ? 1 : -1); })
  }

  @Builder
  private Pages() {
    Row({ space: 8 }) {
      ForEach(this.previewIndices(), (index: number) => {
        BoardPageTile({
          dark: this.dark, active: index === this.page,
          previewWidth: this.tileWidth(), previewHeight: this.tileHeight(),
          model: this.preview(index, this.tileWidth(), this.tileHeight()),
          onPick: () => this.onCommand('jump:' + index)
        })
      }, (index: number) => index + ':' + this.tileWidth() + ':' + this.tileHeight() + ':' + this.page)
    }.width('100%').justifyContent(FlexAlign.Center).margin({ bottom: 8 })
    if (this.count > this.tileCount()) {
      Row() {
        this.GroupArrow(false, this.group() > 0)
        Text((this.group() * this.tileCount() + 1) + ' – ' +
          Math.min(this.count, (this.group() + 1) * this.tileCount()) + ' / ' + this.count)
          .layoutWeight(1).fontColor(themeTokens(this.dark).textSecondary).textAlign(TextAlign.Center).fontSize(14)
        this.GroupArrow(true, (this.group() + 1) * this.tileCount() < this.count)
      }.width('100%').margin({ bottom: 4 })
    }
  }

  private title(): string {
    if (this.sheet === 'paper') return t('board.more.canvasPaper');
    if (this.sheet === 'pages') return t('board.more.pageManagement');
    if (this.sheet === 'layers') return t('app.module.inkLayers');
    if (this.sheet === 'files') return t('board.more.file');
    if (this.sheet === 'eraser') return t('board.toolbar.eraser');
    if (this.sheet === 'documentPages') return t('app.courseware.page');
    return t('board.toolbar.more');
  }

  private columns(): number {
    if (this.sheet === 'layers' || this.sheet === 'eraser' || this.sheet === 'files') return 1;
    return Math.min(this.layout().columns, 2);
  }

  private menuHeight(): number {
    const limit = Math.max(92, this.heightVp - (this.topPopup() ? this.writingTop + 82 :
      this.anchoredFile() || this.anchoredMore() || this.anchoredLayer() ? 98 : 24));
    const rows = this.sheet === 'more' ? mobileMoreRows(this.sections().map((item: PhoneTool): string => item.id), this.columns()) :
      Math.ceil(this.visibleTools().length / this.columns());
    let content = rows * 54 + 84;
    if (this.sheet === 'files') content = rows * 48 + 82 + 3 * 11;
    if (this.sheet === 'more') {
      content += (this.inlineMoreTabs() ? 0 : 54) + Math.ceil(this.handwritingTools().length / this.columns()) * 54;
      content += Math.ceil(this.priorityTools().length / mobileMoreColumns(this.widthVp)) * 58;
    }
    if (this.sheet === 'documentPages') content = 155;
    if (this.sheet === 'eraser') content = 352;
    if (this.sheet === 'pages') content += this.tileHeight() + 50 + (this.count > this.tileCount() ? 48 : 0);
    if (this.sheet === 'layers') content += 60 + Math.min(6, this.layerCount) * 54;
    if (this.sheet === 'paper') content += (this.paperColumns() === 4 ? 204 : 408) + 62 + (this.paperHasGrid() ? 78 : 0);
    return Math.min(limit, Math.min(content, this.layout().compact ? this.heightVp * 0.82 : this.sheet === 'more' ? 514 : 590));
  }

  private anchoredFile(): boolean {
    return this.sheet === 'files' && !this.layout().compact;
  }

  private anchoredMore(): boolean {
    return (this.sheet === 'more' || this.sheet === 'paper') && !this.layout().compact;
  }

  private topPopup(): boolean {
    return this.writingBar && (this.anchoredMore() || this.sheet === 'eraser');
  }

  private anchoredLayer(): boolean {
    return this.sheet === 'layers' && !this.layout().compact;
  }

  private paperColumns(): number {
    return this.widthVp >= 350 ? 4 : 2;
  }

  private paperSize(): number {
    return Math.max(40, Math.floor((Math.min(this.widthVp, 476) - 26) / this.paperColumns()) - 22);
  }

  private paperHasGrid(): boolean {
    return ['Grid', 'Dotted', 'Lined', 'Coordinate'].includes(this.paperName);
  }

  private paperPreview(name: string): BoardPreview {
    let key = 'board.canvas.whiteboard';
    if (name === 'Black') key = 'board.canvas.blackboard';
    if (name === 'Green') key = 'board.canvas.greenBoard';
    if (name === 'Cream') key = 'board.canvas.creamPaper';
    if (name === 'Grid') key = 'board.canvas.gridPaper';
    if (name === 'Dotted') key = 'modules.infinite.paper.dotted';
    if (name === 'Lined') key = 'board.canvas.linedPaper';
    if (name === 'Coordinate') key = 'board.canvas.coordinatePaper';
    return { name: t(key), paper: this.paperColor(name), pattern: name, paths: [], items: [] };
  }

  @Builder
  private PaperChoices() {
    Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Center }) {
      ForEach(['White', 'Black', 'Green', 'Cream', 'Grid', 'Dotted', 'Lined', 'Coordinate'], (name: string) => {
        BoardPageTile({ dark: this.dark, sample: true, active: this.paperName === name,
          previewWidth: this.paperSize(), previewHeight: 44, model: this.paperPreview(name),
          onPick: () => this.onCommand('paper:' + name)
        }).margin({ left: 3, right: 3, bottom: 6 })
      }, (name: string) => name + ':' + this.paperSize())
    }.width('100%')
    if (this.paperHasGrid()) {
      Column() {
        Row() {
          Text(t('board.canvas.gridSpacing')).layoutWeight(1).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
          Text(Math.round(this.paperSpacing).toString()).fontSize(14).fontColor(themeTokens(this.dark).accent)
        }.width('100%')
        Slider({ value: this.paperSpacing, min: 12, max: 160, step: 1 }).width('100%').height(44)
          .trackThickness(4).blockSize({ width: 16, height: 16 }).blockColor(themeTokens(this.dark).accent)
          .selectedColor(themeTokens(this.dark).accent).trackColor(this.dark ? '#40FFFFFF' : '#28000000')
          .accessibilityText(t('board.canvas.gridSpacing'))
          .onChange((value: number, mode: SliderChangeMode) => {
            this.paperSpacing = value;
            if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) this.onCommand('spacing:' + value);
          })
      }.width('100%').padding({ left: 10, right: 10, top: 8 })
    }
    Divider().color(themeTokens(this.dark).stroke).margin({ top: 4, bottom: 4 })
    Row({ space: 6 }) {
      this.ButtonItem('boardZoomOut', t('modules.infinite.command.zoomOut'), WindowsGlyph.ZoomOut)
      Button(Math.round(this.boardZoom * 100) + '%', { type: ButtonType.Normal })
        .width(92).height(48).fontSize(15).borderRadius(7).fontColor(themeTokens(this.dark).accent)
        .backgroundColor(themeTokens(this.dark).accentSoft).accessibilityText(t('board.more.resetCanvas'))
        .bindTips(t('board.more.resetCanvas')).onClick(() => this.onCommand('boardReset'))
      this.ButtonItem('boardZoomIn', t('modules.infinite.command.zoomIn'), WindowsGlyph.ZoomIn)
      this.ButtonItem('fitContent', t('modules.infinite.command.fitContent'), WindowsGlyph.FitPage)
    }.width('100%').justifyContent(FlexAlign.Center)
  }

  private moreTabs(): string[] {
    const items = this.sections();
    return ['quick', 'view', 'extensions'].filter((key: string) =>
      (key === 'quick' && this.priorityTools().length > 0) || this.moreCommands(items, key).length > 0 ||
      (key === 'view' && this.allowInkCommands));
  }

  private tabTitle(key: string): string {
    if (key === 'extensions') return t('board.more.subjectsAndExtensions');
    if (key === 'view') return t(this.mode === 'board' ? 'board.more.canvasAndView' : 'settings.row.view');
    return t('board.more.quickTools');
  }

  private activeTab(): string {
    const tabs = this.moreTabs();
    return tabs.includes(this.moreGroup) ? this.moreGroup : tabs[0];
  }

  private visibleTools(): PhoneTool[] {
    if (this.sheet !== 'more') return this.sections();
    return this.moreCommands(this.sections(), this.activeTab());
  }

  private moreCommands(items: PhoneTool[], group: string): PhoneTool[] {
    const priority = this.mode === 'board' ? mobileMorePriority(items.map((item: PhoneTool): string => item.id)) : [];
    return items.filter((item: PhoneTool): boolean => !priority.includes(item.id) &&
      (mobileToolSection(item.id) === group || (group === 'view' && item.id === 'toggleCollapse')));
  }

  private handwritingTools(): PhoneTool[] {
    if (!this.allowInkCommands) return [];
    return [new PhoneTool('smartScriptSettings', t('settings.writing.smartScript.title'), WindowsGlyph.Assistant),
      new PhoneTool('smartScriptPage', t('app.smartScript.refinePage'), WindowsGlyph.PenWpf)];
  }

  private priorityTools(): PhoneTool[] {
    if (this.mode !== 'board') return [];
    const items = this.sections();
    const ordered: PhoneTool[] = [];
    for (const id of mobileMorePriority(items.map((item: PhoneTool): string => item.id))) {
      const item = items.find((tool: PhoneTool): boolean => tool.id === id);
      if (item !== undefined) ordered.push(item);
    }
    return ordered;
  }

  private settingsInMenuHeader(): boolean { return this.sheet === 'more'; }

  private inlineMoreTabs(): boolean { return this.sheet === 'more' && this.heightVp < 360 && this.widthVp >= 440; }

  private priorityWidth(): string { return (100 / mobileMoreColumns(this.widthVp)).toString() + '%'; }

  @Builder
  private BoardPriorityTools() {
    Flex({ wrap: FlexWrap.Wrap }) {
      ForEach(this.priorityTools(), (item: PhoneTool) => {
        Button({ type: ButtonType.Normal }) {
          Column({ space: 3 }) {
            this.Glyph(item.glyph)
            Text(item.text).fontSize(13).minFontSize(this.widthVp <= 360 ? 10 : 13).maxFontSize(13).maxLines(2)
              .heightAdaptivePolicy(TextHeightAdaptivePolicy.MIN_FONT_SIZE_FIRST).textAlign(TextAlign.Center).width('100%')
              .fontColor(themeTokens(this.dark).textPrimary).textOverflow({ overflow: TextOverflow.Ellipsis })
          }.width('100%').justifyContent(FlexAlign.Center)
        }.width(this.priorityWidth()).constraintSize({ minHeight: 58 })
          .padding({ left: this.widthVp <= 360 ? 4 : 9, right: this.widthVp <= 360 ? 4 : 9, top: 4, bottom: 4 })
          .borderRadius(8)
          .backgroundColor(Color.Transparent).accessibilityText(item.text).bindTips(item.text)
          .enabled(this.commandEnabled(item.id, item.enabled)).hoverEffect(HoverEffect.Highlight)
          .onClick(() => this.onCommand(item.id))
      }, (item: PhoneTool) => item.id)
    }.width('100%').margin({ bottom: 4 })
    Divider().color(themeTokens(this.dark).stroke).margin({ top: 2, bottom: 6 })
  }

  @Builder
  private MenuCommand(item: PhoneTool) {
    Row({ space: 10 }) {
      if (item.id === 'eraserLasso') {
        SelectionRegionIcon({ color: this.active(item.id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
      } else {
        ToolbarGlyph({ codepoint: item.glyph, iconSize: 22, regular: this.regular, useIconFont: this.useIconFont,
          color: this.active(item.id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
      }
      Text(item.text).fontSize(14).maxLines(3).textOverflow({ overflow: TextOverflow.Ellipsis })
        .fontColor(item.id === 'pageRemove' || item.id === 'clearPage' ?
          (this.dark ? '#FFFFB4AB' : '#FFB42318') : themeTokens(this.dark).textPrimary).layoutWeight(1)
    }
    .width(this.columns() === 2 ? '49%' : '99%').constraintSize({ minHeight: 50 })
    .padding({ left: 10, right: 8, top: 8, bottom: 8 }).margin({ right: '1%', bottom: 4 }).borderRadius(7)
    .backgroundColor(this.active(item.id) ? (this.dark ? '#FF273E57' : '#FFE4F1FD') : themeTokens(this.dark).surfaceAlt)
    .enabled(this.commandEnabled(item.id, item.enabled)).opacity(this.commandEnabled(item.id, item.enabled) ? 1 : 0.38)
    .focusable(true).accessibilityGroup(true).hoverEffect(HoverEffect.Highlight)
    .accessibilityText(item.text).onClick(() => this.onCommand(item.id))
  }

  @Builder
  private MoreTabs() {
    Row({ space: 3 }) {
      ForEach(this.moreTabs(), (key: string) => {
        Button({ type: ButtonType.Normal }) {
          Text(this.tabTitle(key)).fontSize(14).minFontSize(11).maxFontSize(14).maxLines(2)
            .textAlign(TextAlign.Center).textOverflow({ overflow: TextOverflow.Ellipsis })
            .fontWeight(this.activeTab() === key ? FontWeight.Medium : FontWeight.Regular)
            .fontColor(this.activeTab() === key ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
        }.layoutWeight(1).height(44).padding({ left: 4, right: 4 })
          .backgroundColor(this.activeTab() === key ? themeTokens(this.dark).surface : Color.Transparent)
          .border({ width: this.activeTab() === key ? 1 : 0, color: themeTokens(this.dark).stroke, radius: 7 })
          .accessibilityText(this.tabTitle(key)).accessibilitySelected(this.activeTab() === key)
          .onClick(() => {
            this.moreGroup = key;
            this.menuScroller.scrollEdge(Edge.Top);
          })
      }, (key: string) => key)
    }.width('100%').layoutWeight(this.inlineMoreTabs() ? 1 : 0)
      .padding(3).margin({ bottom: this.inlineMoreTabs() ? 0 : 6 })
      .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(9)
  }

  @Builder
  private FileCommands() {
    ForEach(this.sections(), (item: PhoneTool, index: number) => {
      if (index === 2 || index === 4 || index === 6) {
        Divider().color(themeTokens(this.dark).stroke).margin({ top: 5, bottom: 5 })
      }
      Row({ space: 12 }) {
        this.Glyph(item.glyph)
        Text(item.text).fontSize(14).maxLines(2).fontColor(themeTokens(this.dark).textPrimary)
          .layoutWeight(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        if (item.id === 'boardLibrary') {
          this.Glyph(WindowsGlyph.PageRight)
        }
      }.width('100%').constraintSize({ minHeight: 48 })
        .padding({ left: 10, right: 10, top: 5, bottom: 5 }).borderRadius(7)
        .focusable(true).accessibilityGroup(true).accessibilityText(item.text)
        .hoverEffect(HoverEffect.Highlight).enabled(this.commandEnabled(item.id, item.enabled))
        .opacity(this.commandEnabled(item.id, item.enabled) ? 1 : 0.38)
        .onClick(() => this.onCommand(item.id))
    }, (item: PhoneTool) => item.id)
  }

  @Builder
  private LayerHeader() {
    Row({ space: 4 }) {
      Text(t('app.board.layerLabel', this.layer + 1, this.layerCount)).layoutWeight(1)
        .fontSize(14).maxLines(2).minFontSize(11).maxFontSize(14).fontColor(themeTokens(this.dark).textSecondary)
      this.ButtonItem('layerClear', t('floatingBar.clear.label'), WindowsGlyph.Eraser)
      this.ButtonItem('layerDelete', t('dialogs.common.delete'), WindowsGlyph.Delete)
      Button(t('modules.other.inkLayers.layer.new'), { type: ButtonType.Normal }).height(48).borderRadius(7).fontSize(14)
        .constraintSize({ minWidth: 76, maxWidth: '35%' }).padding({ left: 10, right: 10 })
        .backgroundColor(themeTokens(this.dark).accent).fontColor(this.dark ? Color.Black : Color.White)
        .enabled(this.commandEnabled('layerAdd', true)).onClick(() => this.onCommand('layerAdd'))
    }.width('100%').padding({ left: 10, right: 6 }).margin({ bottom: 8 })
  }

  private revealLayer(): void {
    if (this.sheet !== 'layers') return;
    const row = this.layerCount - 1 - this.layer;
    const viewport = this.menuHeight() - 144;
    this.menuScroller.scrollTo({ xOffset: 0, yOffset: Math.max(0, 54 * row - Math.max(0, (viewport - 54) / 2)) });
  }

  @Builder
  private Layers() {
    ForEach(mobilePages(this.layerCount).reverse(), (index: number) => {
      Button({ type: ButtonType.Normal }) {
        Row({ space: 12 }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.MapLayers, iconSize: 22, regular: this.regular, useIconFont: this.useIconFont,
            color: this.layer === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
          Text(index === 0 ? t('modules.other.inkLayers.layer.base') : t('modules.other.inkLayers.layer.name', index + 1))
            .layoutWeight(1).fontSize(14)
            .fontColor(themeTokens(this.dark).textPrimary)
          if (this.layer === index) {
            this.Glyph(WindowsGlyph.CheckMark, true)
          }
        }.width('100%')
      }.width('100%').height(50).padding({ left: 12, right: 14 }).margin({ bottom: 4 }).borderRadius(7)
        .backgroundColor(this.layer === index ? (this.dark ? '#FF273E57' : '#FFE4F1FD') : Color.Transparent)
        .accessibilitySelected(this.layer === index)
        .onClick(() => this.onCommand('layer:' + index))
    }, (index: number) => index.toString())
  }

  @Builder
  private EraserChoices() {
    Row({ space: 5 }) {
      ForEach(this.sections(), (item: PhoneTool) => {
        Button({ type: ButtonType.Normal }) {
          Column({ space: 5 }) {
            if (item.id === 'eraserLasso') {
              Stack({ alignContent: Alignment.BottomEnd }) {
                SelectionRegionIcon({ color: this.active(item.id) ? themeTokens(this.dark).accent :
                  themeTokens(this.dark).textPrimary }).margin({ right: 5, bottom: 2 })
                ToolbarGlyph({ codepoint: WindowsGlyph.Eraser, iconSize: 11,
                  regular: this.regular, useIconFont: this.useIconFont,
                  color: this.active(item.id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
              }.width(29).height(25)
            } else {
              ToolbarGlyph({ codepoint: item.glyph, iconSize: 22, regular: this.regular, useIconFont: this.useIconFont,
                color: this.active(item.id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
            }
            Text(item.text).maxLines(2).fontSize(13).minFontSize(11).maxFontSize(13)
              .fontColor(this.active(item.id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
              .textAlign(TextAlign.Center).textOverflow({ overflow: TextOverflow.Ellipsis })
          }
        }.height(72).layoutWeight(1).padding(4).borderRadius(8)
          .backgroundColor(this.active(item.id) ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
          .border({ radius: 8, width: this.active(item.id) ? 1 : 0, color: themeTokens(this.dark).accent })
          .accessibilityText(item.text).accessibilitySelected(this.active(item.id))
          .enabled(this.commandEnabled(item.id, item.enabled))
          .onClick(() => this.onCommand(item.id))
      }, (item: PhoneTool) => item.id)
    }.width('100%')
    if (!this.active('eraserLasso')) this.EraserDiameterControls()
    if (this.active('eraserCircle')) {
      Row() {
        Text(t('settings.writing.speedEraser.title')).layoutWeight(1).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
        Toggle({ type: ToggleType.Switch, isOn: this.speedEraser })
          .accessibilityText(t('settings.writing.speedEraser.title'))
          .onChange((value: boolean) => this.onSpeed(value))
      }.width('100%').height(52).padding({ left: 6, right: 6 })
    }
  }

  @Builder
  private EraserDiameterControls() {
    Row() {
      Text(t('controls.eraserPalette.size')).fontSize(14).layoutWeight(1).fontColor(themeTokens(this.dark).textPrimary)
      Text((this.sliderDiameter || this.eraserDiameter).toString() + ' px').fontSize(14).fontColor(themeTokens(this.dark).accent)
    }.height(42).width('100%').padding({ left: 6, right: 6 })
    Row({ space: 4 }) {
      ForEach(ERASER_DIAMETERS, (value: number, i: number) => {
        Button({ type: ButtonType.Normal }) {
          Column({ space: 3 }) {
            Stack() {
              Row().width(9 + i * 5).height(9 + i * 5).borderRadius(16)
                .border({ radius: 16, width: 1.6, color: themeTokens(this.dark).accent })
                .backgroundColor(themeTokens(this.dark).surface)
            }.height(30).width('100%')
            Text(value.toString()).fontSize(13).maxLines(1).fontColor(themeTokens(this.dark).textPrimary)
          }
        }.layoutWeight(1).height(57).padding(0).borderRadius(7)
          .backgroundColor(Math.abs(this.eraserDiameter - value) < 0.6 ? themeTokens(this.dark).accentSoft : Color.Transparent)
          .accessibilitySelected(Math.abs(this.eraserDiameter - value) < 0.6)
          .accessibilityText(t('controls.eraserPalette.diameter') + ' ' + value.toString() + ' px')
          .bindTips(value.toString() + ' px').onClick(() => { this.sliderDiameter = 0; this.onDiameter(value); })
      }, (value: number) => value.toString())
    }.width('100%')
    Slider({ min: 10, max: 200, step: 1, value: this.sliderDiameter || this.eraserDiameter })
      .width('100%').height(40).accessibilityText(t('controls.eraserPalette.diameter'))
      .onChange((value: number, mode: SliderChangeMode) => {
        this.sliderDiameter = value;
        if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) {
          this.onDiameter(value);
          this.sliderDiameter = 0;
        }
      })
  }

  @Builder
  private Menu() {
    Column() {
      Row({ space: 6 }) {
        this.ButtonItem('back', t('dialogs.common.back'), WindowsGlyph.Back)
        if (this.inlineMoreTabs()) {
          this.MoreTabs()
        } else {
          Text(this.title()).layoutWeight(1).fontSize(19)
            .fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary).maxLines(2)
        }
        if (this.settingsInMenuHeader()) {
          this.ButtonItem('settings', t('board.more.settings'), WindowsGlyph.Settings)
        }
        if (this.canGoUp) this.ButtonItem('dismiss', t('dialogs.common.close'), WindowsGlyph.Close)
      }.width('100%')
      Divider().color(this.dark ? '#26FFFFFF' : '#1C000000').margin({ top: 4, bottom: 8 })
      if (this.sheet === 'more' && !this.inlineMoreTabs()) {
        this.MoreTabs()
      } else if (this.sheet === 'layers') {
        this.LayerHeader()
      }
      Scroll(this.menuScroller) {
        Column() {
          if (this.sheet === 'more' && this.activeTab() === 'quick' && this.priorityTools().length > 0) {
            this.BoardPriorityTools()
          }
          if (this.sheet === 'eraser') {
            this.EraserChoices()
          } else if (this.sheet === 'layers') {
            this.Layers()
          } else if (this.sheet === 'paper') {
            this.PaperChoices()
          } else if (this.sheet === 'files') {
            this.FileCommands()
          } else if (this.sheet === 'pages') {
            this.Pages()
          } else if (this.sheet === 'documentPages') {
            Row({ space: 8 }) {
              TextInput({ text: this.pageInput, placeholder: '1 – ' + this.count }).type(InputType.Number)
                .layoutWeight(1).height(48).accessibilityText(t('app.courseware.page'))
                .onChange((text: string) => { this.pageInput = text; })
              Button(t('board.common.confirm')).height(48)
                .enabled(documentPageIndex(this.pageInput, this.count) >= 0)
                .onClick(() => { this.onCommand('jump:' + documentPageIndex(this.pageInput, this.count)); this.pageInput = ''; })
            }.width('100%')
          }
          if (this.sheet === 'more' && this.activeTab() === 'view' && this.allowInkCommands) {
            Flex({ wrap: FlexWrap.Wrap }) {
              ForEach(this.handwritingTools(), (item: PhoneTool) => this.MenuCommand(item), (item: PhoneTool) => item.id)
            }.width('100%').margin({ bottom: 3 })
          }
          Flex({ wrap: FlexWrap.Wrap }) {
            ForEach(this.sheet === 'files' || this.sheet === 'eraser' ? [] : this.visibleTools(), (item: PhoneTool) => {
              this.MenuCommand(item)
            }, (item: PhoneTool) => item.id + item.text + ':' + item.enabled)
          }.width('100%')
        }.width('100%').onSizeChange(() => this.revealLayer())
      }.width('100%').layoutWeight(1).align(Alignment.Top).scrollBar(BarState.Auto)
    }.padding({ left: 10, right: 10, bottom: 10, top: 4 })
      .width(this.sheet === 'more' && this.layout().compact ? Math.max(1, this.widthVp - 2 * this.layout().margin) : '100%')
      .height(this.menuHeight()).constraintSize({ maxWidth: this.sheet === 'layers' || this.sheet === 'eraser' ? 380 :
        this.sheet === 'files' ? (this.anchoredFile() ? 330 : 440) : this.sheet === 'more' || this.sheet === 'paper' ? 476 : 540 })
      .margin({ top: this.topPopup() ? this.writingTop + 65 : this.anchoredFile() || this.anchoredLayer() ? 68 : 0,
        left: this.anchoredFile() ? 12 : 0, right: this.anchoredMore() || this.anchoredLayer() ? 12 :
          this.sheet === 'more' && this.layout().side ? this.layout().margin : 0,
        bottom: this.anchoredMore() && !this.writingBar ? 84 :
          this.sheet === 'more' && this.layout().compact && !this.layout().side ? this.layout().margin : 0 })
      .backgroundColor(this.sheet === 'files' ? themeTokens(this.dark).surfaceAlt : themeTokens(this.dark).surface)
      .border({ width: 1, color: themeTokens(this.dark).stroke, radius: 12 }).shadow(ShadowStyle.OUTER_DEFAULT_SM)
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  build() {
    Stack({ alignContent: this.layout().side ? Alignment.End : Alignment.Bottom }) {
      if (!this.fullscreen && (this.layout().compact || !this.sheet)) {
        Stack({ alignContent: this.layout().side ? Alignment.End : Alignment.Bottom }) {
          if (!this.searchOpen && (!this.folded || this.mode === 'board' || this.mode === 'courseware')) {
            Stack({ alignContent: this.startScreen ? Alignment.TopEnd :
              this.mode === 'board' || this.mode === 'courseware' ? Alignment.TopStart : Alignment.Top }) {
              if (this.startScreen) {
                this.ButtonItem('settings', t('board.more.settings'), WindowsGlyph.Settings)
              } else if (this.folded) {
                Row() {
                  this.ButtonItem('navigateBack', t('dialogs.common.back'), WindowsGlyph.Back)
                }.backgroundColor(themeTokens(this.dark).surface).borderRadius(10)
                  .shadow(ShadowStyle.OUTER_DEFAULT_SM).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
              } else {
                this.Navigation()
              }
            }.width('100%').height('100%').padding({ top: this.layout().margin, left: this.layout().margin,
              right: this.layout().side ? 68 : this.layout().margin }).hitTestBehavior(HitTestMode.None)
          }
          this.Rail()
        }.width('100%').height('100%')
          .padding({ right: this.layout().side ? this.layout().margin : 0,
            bottom: !this.layout().side ? this.layout().margin : 0 })
          .accessibilityLevel(this.sheet ? 'no-hide-descendants' : 'auto')
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.sheet.length > 0) {
        Stack({ alignContent: this.anchoredFile() ? Alignment.TopStart : this.anchoredLayer() ? Alignment.TopEnd :
          this.topPopup() ? (this.sheet === 'eraser' ? Alignment.Top : Alignment.TopEnd) :
          this.anchoredMore() ? Alignment.BottomEnd :
          this.layout().compact ? (this.layout().side ? Alignment.End : Alignment.Bottom) : Alignment.Center }) {
          Row().width('100%').height('100%')
            .backgroundColor(this.anchoredFile() || this.anchoredMore() || this.anchoredLayer() ? '#14000000' : '#48000000')
            .onClick(() => this.onCommand('dismiss'))
          this.Menu()
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
      }
    }.width('100%').height('100%')
      .hitTestBehavior(this.sheet ? HitTestMode.Default : HitTestMode.None)
  }
}
