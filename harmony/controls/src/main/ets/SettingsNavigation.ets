import { t } from '@inkcanvas/core';
import { IconGlyph } from './IconGlyph';

export enum SettingsPage {
  General,
  Writing,
  Canvas,
  Touch,
  Appearance,
  Presentation,
  Lottery,
  Extensions,
  Backup,
  Storage,
  About
}

interface SettingsCategory {
  titleKey: string;
  glyph: number;
  groupKey: string;
  keywordsKey: string;
}

const categories: SettingsCategory[] = [
  { titleKey: 'settings.nav.general', glyph: 0xF610, groupKey: 'settings.nav.groupUsage', keywordsKey: 'settings.nav.general.keywords' },
  { titleKey: 'settings.nav.writing', glyph: 0xF3DD, groupKey: 'settings.nav.groupUsage', keywordsKey: 'settings.nav.writing.keywords' },
  { titleKey: 'settings.nav.canvas', glyph: 0xF1E3, groupKey: 'settings.nav.groupUsage', keywordsKey: 'settings.nav.canvas.keywords' },
  { titleKey: 'settings.nav.touch', glyph: 0xE6E5, groupKey: 'settings.nav.groupUsage', keywordsKey: 'settings.nav.touch.keywords' },
  { titleKey: 'settings.nav.appearance', glyph: 0xF2F6, groupKey: 'settings.nav.groupUsage', keywordsKey: 'settings.nav.appearance.keywords' },
  { titleKey: 'settings.nav.presentation', glyph: 0xF6F3, groupKey: 'settings.nav.groupClassroom', keywordsKey: 'settings.nav.presentation.keywords' },
  { titleKey: 'settings.nav.lottery', glyph: 0xF5B3, groupKey: 'settings.nav.groupClassroom', keywordsKey: 'settings.nav.lottery.keywords' },
  { titleKey: 'settings.nav.modules', glyph: 0xF4DD, groupKey: 'settings.nav.groupClassroom', keywordsKey: 'settings.nav.modules.keywords' },
  { titleKey: 'settings.nav.archive', glyph: 0xF68A, groupKey: 'settings.nav.groupData', keywordsKey: 'settings.nav.archive.keywords' },
  { titleKey: 'settings.nav.storage', glyph: 0xF41D, groupKey: 'settings.nav.groupData', keywordsKey: 'settings.nav.storage.keywords' },
  { titleKey: 'settings.nav.about', glyph: 0xF4AB, groupKey: 'settings.nav.groupData', keywordsKey: 'settings.nav.about.keywords' }
];

export function settingsPageTitle(page: SettingsPage): string {
  return t(categories[page].titleKey);
}

@Component
export struct SettingsNavigation {
  @Prop page: SettingsPage = SettingsPage.General;
  @Prop query: string = '';
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop regular: boolean = true;
  onSelect: (page: SettingsPage) => void = () => {};

  private matches(category: SettingsCategory, query: string): boolean {
    const text = (t(category.titleKey) + ' ' + t(category.groupKey) + ' ' + t(category.keywordsKey)).toLowerCase();
    return query.trim().toLowerCase().split(/\s+/).every((term: string) => text.includes(term));
  }

  private pages(query: string): SettingsPage[] {
    return categories.map((_: SettingsCategory, index: number) => index as SettingsPage)
      .filter((page: SettingsPage) => this.matches(categories[page], query));
  }

  build() {
    Scroll() {
      Column({ space: 3 }) {
        if (this.pages(this.query).length === 0) {
          Text(t('settings.search.noResults'))
            .fontSize(13)
            .fontColor(this.dark ? '#BFFFFFFF' : '#99000000')
            .padding(12)
        }
        ForEach(this.pages(this.query), (page: SettingsPage) => {
          if (page === SettingsPage.General || page === SettingsPage.Presentation || page === SettingsPage.Backup ||
            (this.query.trim().length > 0 && !this.pages(this.query).some((earlier: SettingsPage) =>
              earlier < page && categories[earlier].groupKey === categories[page].groupKey))) {
            Text(t(categories[page].groupKey))
              .fontSize(12)
              .fontColor(this.dark ? '#BFFFFFFF' : '#99000000')
              .padding({ left: 12, top: 12, bottom: 5 })
          }
          Button({ type: ButtonType.Normal, stateEffect: true }) {
            Row({ space: 10 }) {
              IconGlyph({ symbol: '', fallback: '', size: 18, color: this.dark ? Color.White : '#1B1B1B',
                enabled: false, useIconFont: this.useIconFont,
                fluentCodepoint: categories[page].glyph, regular: this.regular })
              Text(t(categories[page].titleKey))
                .fontSize(14)
                .fontColor(this.dark ? Color.White : '#1B1B1B')
                .layoutWeight(1)
                .maxLines(1)
                .textOverflow({ overflow: TextOverflow.Ellipsis })
            }
            .width('100%')
            .padding({ left: 12, right: 10 })
          }
          .width('100%')
          .constraintSize({ minHeight: 42 })
          .padding(0)
          .borderRadius(6)
          .backgroundColor(this.page === page ? (this.dark ? '#405681AB' : '#1E0067C0') : Color.Transparent)
          .accessibilityText(t(categories[page].titleKey))
          .accessibilitySelected(this.page === page)
          .onClick(() => this.onSelect(page))
        }, (page: SettingsPage) => page.toString())
      }
      .width('100%')
      .alignItems(HorizontalAlign.Start)
      .padding({ left: 8, right: 8, bottom: 12 })
    }
    .width('100%')
    .height('100%')
    .align(Alignment.TopStart)
    .scrollBar(BarState.Auto)
  }
}
