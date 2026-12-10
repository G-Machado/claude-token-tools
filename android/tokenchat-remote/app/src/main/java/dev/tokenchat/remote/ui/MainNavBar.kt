package dev.tokenchat.remote.ui

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.DateRange
import androidx.compose.material.icons.filled.Home
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.data.ManagerInfo
import dev.tokenchat.remote.ui.theme.LocalTokenColors

enum class Section { Sessions, Manager, History }

/** The dedicated buttons, the same on every top-level screen: Manager is the organogram and the manager chat as one
 *  section. Tapping the current section does nothing. The manager tab has no Sessions row: [manager]'s state dot
 *  (yellow while it needs you), context and cache life ride on the Manager item instead. */
@Composable
fun MainNavBar(current: Section, onSection: (Section) -> Unit, manager: ManagerInfo? = null) {
    val c = LocalTokenColors.current
    NavigationBar(containerColor = c.card) {
        for ((s, icon) in listOf(Section.Sessions to Icons.Filled.Home, Section.Manager to Icons.Filled.AccountCircle,
            Section.History to Icons.Filled.DateRange)) {
            val m = manager.takeIf { s == Section.Manager }
            NavigationBarItem(selected = s == current, onClick = { if (s != current) onSection(s) },
                label = {
                    val badge = m?.badge.orEmpty()
                    when {
                        m?.needs == true -> Text("Needs you", color = c.yellow)
                        badge.isNotEmpty() -> Text("${s.name} · $badge", fontSize = 11.sp)
                        else -> Text(s.name)
                    }
                },
                icon = {
                    if (m == null) Icon(icon, contentDescription = null)
                    else BadgedBox(badge = {
                        Badge(containerColor = when {
                            m.needs -> c.yellow
                            m.state == "working" -> c.blue
                            m.state == "exited" -> c.faint
                            else -> c.green
                        })
                    }) { Icon(icon, contentDescription = "Manager: ${if (m.needs) "needs you" else m.state}") }
                })
        }
    }
}
