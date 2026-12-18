import sys, os
base = r'C:\Users\gabri\Documents\claude-token-tools\windows\token-chat\src\TokenChat.App' + os.sep

def edit(name, pairs):
    p = base + name
    s = open(p, encoding='utf-8', newline='').read()
    for old, new in pairs:
        n = s.count(old)
        if n != 1:
            sys.exit(f'{name}: expected 1 got {n}: {old[:80]!r}')
        s = s.replace(old, new)
    open(p, 'w', encoding='utf-8', newline='').write(s)

edit('MainWindow.xaml', [
('''            <!-- the sidebar's organogram row: projects, masters, delegates and the manager on one page -->
            <!-- with the one manager docked on its right, the larger share (65/35): a card click focuses that chat on the card -->
            <Grid x:Name="OrgPage" Grid.Column="2" Margin="0,35,0,0" Visibility="Collapsed">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="35*" MinWidth="260"/>
                    <ColumnDefinition Width="Auto"/>
                    <ColumnDefinition x:Name="ManagerColumn" Width="65*" MinWidth="300"/>
                </Grid.ColumnDefinitions>
                <local:OrgView x:Name="Org"/>
                <GridSplitter x:Name="ManagerSplit" Grid.Column="1" Width="5" HorizontalAlignment="Stretch"
                              Background="{StaticResource Line}" BorderThickness="2,0" BorderBrush="Transparent"/>
                <ContentControl x:Name="ManagerChat" Grid.Column="2" Focusable="False">''',
'''            <!-- the Manager page (the sidebar's Manager row, the MANAGER pill): the board's task table on top, the one manager's
                 chat below it (the tabs, their tasks and the queued ones are the sidebar's rows, which replaced the organogram) -->
            <Grid x:Name="OrgPage" Grid.Column="2" Margin="0,35,0,0" Visibility="Collapsed">
                <Grid.RowDefinitions>
                    <RowDefinition Height="30*" MinHeight="120"/>
                    <RowDefinition Height="Auto"/>
                    <RowDefinition x:Name="ManagerRow" Height="70*" MinHeight="260"/>
                </Grid.RowDefinitions>
                <local:TasksView x:Name="Tasks"/>
                <GridSplitter x:Name="ManagerSplit" Grid.Row="1" Height="5" HorizontalAlignment="Stretch" VerticalAlignment="Stretch"
                              Background="{StaticResource Line}" BorderThickness="0,2" BorderBrush="Transparent"/>
                <ContentControl x:Name="ManagerChat" Grid.Row="2" Focusable="False">'''),
('''ToolTip="the Manager: organogram and manager chat on one page"/>''',
'''ToolTip="the Manager: the board's task table and the manager chat on one page"/>'''),
])

edit('MainWindow.xaml.cs', [
('''        // a card click types nothing into the manager's chat (user 2026-12-10, reversing 12-09's topic line)
        Org.CanTalk = () => _manager.Tab is not null;
''', ''),
('''        Org.Bind(_sidebar);
        Org.SelectTab += Select;
        Org.Unpark += Unpark;
        Org.ShowParked += () => Side.ParkedBox.IsChecked = true;
''', '''        Tasks.Bind(_sidebar);
'''),
('''            ManagerPill.ToolTip = "the Manager: organogram and manager chat on one page (no manager tab open)";
            ManagerDot.Visibility = Visibility.Collapsed;
            return;''',
'''            ManagerPill.ToolTip = "the Manager: the board's task table and the manager chat (no manager tab open)";
            ManagerDot.Visibility = Visibility.Collapsed;
            Side.OrgRow.Content = "Manager";
            Side.OrgRow.ClearValue(ForegroundProperty);
            return;'''),
('''            + " · click: organogram and its chat";''', '''            + " · click: the task table and its chat";
        // the manager on top of the sidebar: its row says the same as the pill
        Side.OrgRow.Content = "Manager" + (needs ? " · needs you" : tab.State == "working" ? " · working" : "") + (badge.Length > 0 ? "   " + badge : "");
        if (needs) Side.OrgRow.SetResourceReference(ForegroundProperty, "Yellow");
        else Side.OrgRow.SetResourceReference(ForegroundProperty, "Text");'''),
('''    GridLength _managerWidth = new(65, GridUnitType.Star);''', '''    GridLength _managerHeight = new(70, GridUnitType.Star);'''),
('''    /// <summary>The manager tab into the organogram's right column (collapsed while there is none).''',
'''    /// <summary>The manager tab into the Manager page's lower row, under the task table (collapsed while there is none).'''),
('''            if (ManagerColumn.Width.Value > 0) _managerWidth = ManagerColumn.Width;
            (ManagerColumn.MinWidth, ManagerColumn.Width) = (0, new GridLength(0));''',
'''            if (ManagerRow.Height.Value > 0) _managerHeight = ManagerRow.Height;
            (ManagerRow.MinHeight, ManagerRow.Height) = (0, new GridLength(0));'''),
('''            (ManagerColumn.MinWidth, ManagerColumn.Width) = (300, _managerWidth);''',
'''            (ManagerRow.MinHeight, ManagerRow.Height) = (260, _managerHeight);'''),
])
print('ok')
