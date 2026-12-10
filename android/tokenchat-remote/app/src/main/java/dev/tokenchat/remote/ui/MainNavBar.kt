package dev.tokenchat.remote.ui

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.DateRange
import androidx.compose.material.icons.filled.Home
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import dev.tokenchat.remote.ui.theme.LocalTokenColors

enum class Section { Sessions, Manager, History }

/** The dedicated buttons, the same on every top-level screen: Manager is the organogram and the manager chat as one
 *  section. Tapping the current section does nothing. */
@Composable
fun MainNavBar(current: Section, onSection: (Section) -> Unit) {
    val c = LocalTokenColors.current
    NavigationBar(containerColor = c.card) {
        for ((s, icon) in listOf(Section.Sessions to Icons.Filled.Home, Section.Manager to Icons.Filled.AccountCircle,
            Section.History to Icons.Filled.DateRange)) {
            NavigationBarItem(selected = s == current, onClick = { if (s != current) onSection(s) }, label = { Text(s.name) },
                icon = { Icon(icon, contentDescription = null) })
        }
    }
}
