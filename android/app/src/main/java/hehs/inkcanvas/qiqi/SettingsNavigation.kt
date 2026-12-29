package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Color
import android.text.Editable
import android.text.InputFilter
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import java.text.Normalizer

/** IDs, group order and glyphs follow SettingsCategoryCatalog. Titles never serve as routes. */
internal enum class SettingsPage(val id: String, val glyph: String, val group: String) {
    GENERAL("general", "Play", "groupUsage"),
    WRITING("writing", "Pen", "groupUsage"),
    CANVAS("canvas", "TVMonitor", "groupUsage"),
    TOUCH("touch", "Touch", "groupUsage"),
    APPEARANCE("appearance", "Color", "groupUsage"),
    SHORTCUTS("shortcuts", "KeyboardClassic", "groupUsage"),
    PRESENTATION("presentation", "SlideList", "groupClassroom"),
    LOTTERY("lottery", "People", "groupClassroom"),
    MODULES("modules", "Library", "groupClassroom"),
    ARCHIVE("archive", "Save", "groupData"),
    STORAGE("storage", "Folder", "groupData"),
    ABOUT("about", "Info", "groupData");

    val title get() = "settings.nav.$id"
}

internal data class SettingsRow(
    val page: SettingsPage,
    val title: String,
    val id: String = title.removePrefix("settings.").removeSuffix(".title"),
    val terms: String = "",
    val group: String? = null,
    val render: InkSheet.() -> Unit,
)

internal fun String.settingsText() = Normalizer.normalize(this, Normalizer.Form.NFKC).trim().lowercase()

/** The same rows back the catalog, search targets and the actual controls. */
internal class SettingsState {
    var page: SettingsPage? = null
    var target: String? = null
    var query = ""
    var previous = ""
    var origin: SettingsPage? = null
    var toolbarLabels: Switch? = null
    var railOffset = 0
    var searchOffset = 0
}

internal fun BoardMenus.settingsMenu(back: (() -> Unit)?, state: SettingsState = SettingsState()) {
    val titleKey = "board.more.settings"
    val context = host
    fun dp(value: Int) = context.dp(value)
    fun reopen() = settingsMenu(back, state)
    val entries = settingsRows(state, ::reopen)
    host.sheet(tr(titleKey)) {
        parent(back ?: {}, showClose = false)
        val navigationList = ui.row(true).apply {
            gravity = Gravity.TOP
            setPadding(dp(8), dp(4), dp(8), dp(14))
        }
        val rail = ScrollView(context).apply {
            layoutParams = LinearLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT)
            addView(navigationList, MATCH_PARENT, WRAP_CONTENT)
            isFillViewport = true
        }
        navigation(rail)
        val pane = ui.row(true).apply { gravity = Gravity.TOP }
        add(pane)
        val search = editor(state.query, tr("settings.search.placeholder")).apply {
            filters = arrayOf(InputFilter.LengthFilter(128))
            imeOptions = EditorInfo.IME_ACTION_SEARCH or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            contentDescription = hint
        }
        val clear = ui.action(tr("dialogs.common.cancel"), "Cancel", caption = false) {
            search.text.clear()
        }
        navigationSearch(ui.row().apply {
            setPadding(0, dp(5), 0, dp(5))
            val box = android.widget.FrameLayout(context)
            box.addView(search, MATCH_PARENT, WRAP_CONTENT)
            box.addView(ui.icon("Search", 19f, ui.secondary),
                android.widget.FrameLayout.LayoutParams(dp(40), dp(48), Gravity.START or Gravity.CENTER_VERTICAL))
            search.setPaddingRelative(dp(41), dp(7), dp(10), dp(7))
            addView(box, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(clear, dp(48), dp(48))
        })
        var split = false
        var initialized = false
        var changing = false
        var builtPage: SettingsPage? = null
        var builtTarget: String? = null
        val keyboard = context.getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        fun setSearch(value: String) {
            changing = true
            search.setText(value)
            search.setSelection(value.length)
            state.query = value
            changing = false
        }
        fun syncLabels() {
            state.toolbarLabels?.apply {
                isEnabled = host.chrome.captionsAvailable
                isChecked = isEnabled && host.chrome.showToolLabels
                alpha = if (isEnabled) 1f else .5f
            }
        }
        fun showDetails(page: SettingsPage) {
            if (builtPage == page && builtTarget == state.target) return
            builtPage = page
            builtTarget = state.target
            state.toolbarLabels = null
            pane.removeAllViews()
            var selected: View? = null
            pane.addView(ui.label(tr(page.title), 20f, bold = true).apply {
                setPaddingRelative(dp(9), dp(9), dp(9), dp(12))
            }, MATCH_PARENT, WRAP_CONTENT)
            if (android.os.Build.VERSION.SDK_INT >= 28) pane.getChildAt(0).isAccessibilityHeading = true
            var group: String? = null
            for (entry in entries.filter { it.page == page }) {
                if (entry.group != group) {
                    group = entry.group
                    group?.let { key ->
                        pane.addView(ui.label(tr(key), 14f, ui.secondary, bold = true).apply {
                            setPaddingRelative(dp(9), dp(14), dp(9), dp(5))
                            if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
                        }, MATCH_PARENT, WRAP_CONTENT)
                    }
                }
                val block = ui.row(true).apply {
                    gravity = Gravity.TOP
                    tag = entry.id
                    if (entry.id == state.target) {
                        background = ui.round(ui.highlight, 8, ui.accent)
                        selected = this
                    }
                }
                rows(block, entry.render)
                pane.addView(block, MATCH_PARENT, WRAP_CONTENT)
            }
            scrollToRow(selected)
        }
        lateinit var render: () -> Unit
        fun select(page: SettingsPage, row: SettingsRow? = null) {
            if (state.query.isNotEmpty()) {
                state.origin = state.page
                state.previous = state.query
                setSearch("")
            } else state.previous = ""
            state.page = page
            state.target = row?.id
            keyboard.hideSoftInputFromWindow(search.windowToken, 0)
            search.clearFocus()
            render()
            updateSize()
        }
        val links = settingLinks(entries, { row -> select(row.page, row) }) { child ->
            state.searchOffset = rail.scrollY
            keyboard.hideSoftInputFromWindow(search.windowToken, 0)
            search.clearFocus()
            openWritingSetting(child, ::reopen)
        }
        render = {
            val active = state.page ?: if (split) SettingsPage.GENERAL else null
            val query = state.query.settingsText()
            val showList = split || active == null || query.isNotEmpty()
            val detail = active != null && (split || query.isEmpty())
            clear.visibility = if (state.query.isEmpty()) View.GONE else View.VISIBLE
            title(if (split || !detail) tr(titleKey) else tr(requireNotNull(active).title))
            rail.visibility = if (showList) View.VISIBLE else View.GONE
            detailVisible(detail)
            if (detail) {
                showDetails(requireNotNull(active))
                pane.getChildAt(0).visibility = if (split) View.VISIBLE else View.GONE
                syncLabels()
            }
            if (showList) {
                val oldScroll = rail.scrollY
                navigationList.removeAllViews()
                var activeRow: View? = null
                rows(navigationList) {
                    val words = query.split(Regex("\\s+"))
                    fun matches(text: String) = text.settingsText().let { key -> words.all(key::contains) }
                    fun category(page: SettingsPage) {
                        val checked = split && query.isEmpty() && active == page
                        command(InkChoice(tr(page.title), page.glyph, checked) { select(page) }, opensMenu = !split)
                        if (checked) activeRow = navigationList.getChildAt(navigationList.childCount - 1)
                    }
                    if (query.isEmpty()) {
                        for ((group, pages) in SettingsPage.entries.groupBy { it.group }) {
                            section(tr("settings.nav.$group"))
                            pages.forEach(::category)
                        }
                    } else {
                        val found = links.filter { link -> words.all(link.index::contains) }
                            .sortedBy { link ->
                                when {
                                    link.normalized == query -> 0
                                    link.normalized.startsWith(query) -> 1
                                    words.all(link.normalized::contains) -> 2
                                    else -> 3
                                }
                            }
                        // Different keys can translate to the same title (e.g. presenter launch and installation).
                        val titleCounts = found.groupingBy { it.normalized }.eachCount()
                        for (link in found) {
                            val subtitle = link.nested || titleCounts.getValue(link.normalized) > 1
                            command(InkChoice(link.label, link.glyph, click = link.open),
                                detail = if (split || subtitle) "" else link.parent, opensMenu = true,
                                subtitle = if (subtitle) link.parent else "")
                        }
                        SettingsPage.entries.filter { page ->
                            matches(page.id + " " + tr(page.title) + " " + tr(page.title + ".keywords"))
                        }.forEach(::category)
                        if (navigationList.childCount == 0) emptyState("Search", tr("settings.search.noResults"))
                    }
                }
                val offset = when {
                    query.isNotEmpty() -> state.searchOffset
                    initialized && !changing -> oldScroll
                    else -> state.railOffset
                }
                rail.post {
                    val selected = activeRow
                    val y = when {
                        selected == null -> offset
                        selected.top < offset -> selected.top
                        selected.bottom > offset + rail.height -> selected.bottom - rail.height
                        else -> offset
                    }
                    rail.scrollTo(0, y.coerceAtLeast(0))
                }
            }
        }
        search.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
            override fun afterTextChanged(s: Editable?) {
                if (changing) return
                if (state.query.isEmpty()) state.railOffset = rail.scrollY
                state.searchOffset = 0
                state.query = s.toString()
                state.previous = ""
                render()
                updateSize()
            }
        })
        onFind = {
            search.requestFocus()
            search.selectAll()
            keyboard.showSoftInput(search, InputMethodManager.SHOW_IMPLICIT)
        }
        onNavigateUp = navigationBack@{
            when {
                state.query.isNotEmpty() -> setSearch("")
                state.previous.isNotEmpty() -> {
                    setSearch(state.previous)
                    state.previous = ""
                    state.page = state.origin
                    state.target = null
                }
                !split && state.page != null -> {
                    state.page = null
                    state.target = null
                }
                else -> return@navigationBack false
            }
            render()
            updateSize()
            true
        }
        onClose = {
            if (state.query.isEmpty()) state.railOffset = rail.scrollY
            else state.searchOffset = rail.scrollY
        }
        onResize = {
            val bounds = host.layout
            val nextSplit = bounds.tablet && bounds.width >= 696
            preferredWidth = if (nextSplit) 892 else minOf(486, bounds.width - bounds.margin * 2)
            val railWidth = if (nextSplit) dp((bounds.width / 3).coerceIn(212, 260)) else MATCH_PARENT
            rail.layoutParams = LinearLayout.LayoutParams(railWidth, MATCH_PARENT)
            rail.setBackgroundColor(if (nextSplit) ui.card else Color.TRANSPARENT)
            if (!initialized || nextSplit != split) {
                split = nextSplit
                render()
                initialized = true
            }
            syncLabels()
        }
    }
}
