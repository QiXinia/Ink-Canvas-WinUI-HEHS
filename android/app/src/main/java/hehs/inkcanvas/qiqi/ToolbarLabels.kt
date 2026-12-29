package hehs.inkcanvas.qiqi

import android.content.Context

/** Keep explicit choices for every workspace and use icons in a fresh profile. */
internal var Context.toolbarLabelsEnabled: Boolean
    get() = getSharedPreferences("workspace", Context.MODE_PRIVATE).getBoolean("toolLabels", false)
    set(value) {
        getSharedPreferences("workspace", Context.MODE_PRIVATE).edit().putBoolean("toolLabels", value).apply()
    }
