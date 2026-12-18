import sys
base = r'C:\Users\gabri\Documents\claude-token-tools\windows\token-chat\src\TokenChat.App\\'

def edit(name, pairs):
    p = base + name
    s = open(p, encoding='utf-8', newline='').read()
    for old, new in pairs:
        n = s.count(old)
        if n != 1:
            sys.exit(f'{name}: expected 1 got {n}: {old[:80]!r}')
        s = s.replace(old, new)
    open(p, 'w', encoding='utf-8', newline='').write(s)

edit('SidebarView.xaml', [
# done toggle beside lite
('''                <CheckBox x:Name="LiteBox" Content="lite"''',
'''                <CheckBox x:Name="DoneBox" Content="done" Style="{StaticResource TextToggle}" Margin="0,1,8,0"
                          ToolTip="today's finished board tasks under their project's rows"/>
                <CheckBox x:Name="LiteBox" Content="lite"'''),
# Manager first, above analytics; its content is set by MainWindow (dot, context, cache)
('''            <ToggleButton x:Name="AnalyticsRow" Foreground="{StaticResource Text}" Margin="0,4,0,0" Click="OnAnalytics"''',
'''            <!-- the manager on top: its state, context and cache ride on the row (MainWindow.UpdateManagerPill); a click opens
                 the Manager page (the board's task table and the manager chat) -->
            <ToggleButton x:Name="OrgRow" Foreground="{StaticResource Text}" Click="OnOrg" Margin="0,4,0,0"
                          ToolTip="the Manager: the board's task table and the manager chat" Content="Manager"
                          Template="{StaticResource PinnedRow}"/>
            <ToggleButton x:Name="AnalyticsRow" Foreground="{StaticResource Text}" Click="OnAnalytics"'''),
('''            <!-- the organogram: manager, projects, sessions, delegates and parked strands on one page -->
            <ToggleButton x:Name="OrgRow" Foreground="{StaticResource Text}" Click="OnOrg"
                          ToolTip="the Manager: organogram (projects, masters, delegates: live state, cost, parked, inbox) and the manager chat" Content="Manager"
                          Template="{StaticResource PinnedRow}"/>
''', ''),
# header: queued chip
('''                                                <ColumnDefinition/>
                                                <ColumnDefinition Width="Auto"/>
                                            </Grid.ColumnDefinitions>
                                            <TextBlock x:Name="Chev"''',
'''                                                <ColumnDefinition/>
                                                <ColumnDefinition Width="Auto"/>
                                                <ColumnDefinition Width="Auto"/>
                                            </Grid.ColumnDefinitions>
                                            <TextBlock x:Name="Chev"'''),
('''                                            <TextBlock Grid.Column="3" Text="{Binding Count}" FontSize="10" Foreground="{StaticResource Faint}"
                                                       VerticalAlignment="Center"/>''',
'''                                            <!-- the board's queued tasks for this project: a click shows them under its last row (Tag: the
                                                 list's header click toggles these instead of folding) -->
                                            <TextBlock Grid.Column="3" Tag="queue" Text="{Binding QueuedLabel}" FontSize="10" Foreground="{StaticResource Dim}"
                                                       Margin="0,0,8,0" VerticalAlignment="Center" Cursor="Hand" Background="Transparent"
                                                       ToolTip="its queued board tasks" Visibility="{Binding HasQueued, Converter={StaticResource Shown}}"/>
                                            <TextBlock Grid.Column="4" Text="{Binding Count}" FontSize="10" Foreground="{StaticResource Faint}"
                                                       VerticalAlignment="Center"/>'''),
# session row: task line + needs, below line 1
('''                            <!-- line 2: the widget's verdict, growth, heat and cycles; parked and the marks on the right -->''',
'''                            <!-- the manager's words for a worker tab (tabs.json): board task, its status, what it is doing; what
                                 it needs from you in yellow -->
                            <TextBlock Text="{Binding TaskLine}" FontSize="11" Foreground="{StaticResource Dim}" Margin="16,2,0,0"
                                       TextTrimming="CharacterEllipsis" ToolTip="{Binding TaskLine}"
                                       Visibility="{Binding HasTask, Converter={StaticResource Shown}}"/>
                            <TextBlock FontSize="11" Foreground="{StaticResource Yellow}" Margin="16,1,0,0" TextWrapping="Wrap" MaxHeight="44"
                                       TextTrimming="CharacterEllipsis" Visibility="{Binding HasNeeds, Converter={StaticResource Shown}}"><Run
                                       Text="needs you: "/><Run Text="{Binding NeedsUser, Mode=OneWay}"/></TextBlock>
                            <!-- line 2: the widget's verdict, growth, heat and cycles; parked and the marks on the right -->'''),
# tasks under the project's last row, after the controls
('''                                        Visibility="{Binding Blocked, Converter={StaticResource Shown}}"/>
                            </StackPanel>
                        </StackPanel>''',
'''                                        Visibility="{Binding Blocked, Converter={StaticResource Shown}}"/>
                            </StackPanel>
                            <!-- the project's queued board tasks (header chip) and today's finished ones ("done"): a dot and the
                                 title; nothing here is clickable, so a click selects the row and types nothing -->
                            <ItemsControl ItemsSource="{Binding Tasks}" Margin="16,5,0,0" Focusable="False"
                                          Visibility="{Binding HasTasks, Converter={StaticResource Shown}}">
                                <ItemsControl.ItemTemplate>
                                    <DataTemplate>
                                        <DockPanel Margin="0,1" ToolTip="{Binding Label}">
                                            <Ellipse x:Name="TDot" Width="6" Height="6" Margin="0,1,7,0" Fill="{StaticResource Faint}" VerticalAlignment="Center"/>
                                            <TextBlock x:Name="TTitle" Text="{Binding Title}" FontSize="11" Foreground="{StaticResource Dim}"
                                                       TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
                                        </DockPanel>
                                        <DataTemplate.Triggers>
                                            <DataTrigger Binding="{Binding State}" Value="plan_review">
                                                <Setter TargetName="TDot" Property="Fill" Value="{StaticResource Orange}"/>
                                            </DataTrigger>
                                            <DataTrigger Binding="{Binding State}" Value="ready">
                                                <Setter TargetName="TDot" Property="Fill" Value="{StaticResource Green}"/>
                                            </DataTrigger>
                                            <DataTrigger Binding="{Binding Done}" Value="True">
                                                <Setter TargetName="TDot" Property="Fill" Value="{StaticResource Blue}"/>
                                                <Setter TargetName="TTitle" Property="Foreground" Value="{StaticResource Faint}"/>
                                                <Setter TargetName="TTitle" Property="TextDecorations" Value="Strikethrough"/>
                                            </DataTrigger>
                                        </DataTemplate.Triggers>
                                    </DataTemplate>
                                </ItemsControl.ItemTemplate>
                            </ItemsControl>
                        </StackPanel>'''),
])

edit('SidebarView.xaml.cs', [
('''            if (ItemsControl.ContainerFromElement(List, e.OriginalSource as DependencyObject) is not ListBoxItem { DataContext: SidebarItem { IsHeader: true } h }) return;
            Toggle(h);''',
'''            if (ItemsControl.ContainerFromElement(List, e.OriginalSource as DependencyObject) is not ListBoxItem { DataContext: SidebarItem { IsHeader: true } h }) return;
            // the "n queued" chip shows the project's board tasks instead of folding the group
            if (e.OriginalSource is FrameworkElement { Tag: "queue" }) Model?.ToggleQueue(((GroupKey)h.Key).Id);
            else Toggle(h);'''),
('''        ParkedBox.Checked += (_, _) => OpenedParked?.Invoke();''',
'''        ParkedBox.Checked += (_, _) => OpenedParked?.Invoke();
        DoneBox.Checked += (_, _) => { if (Model is { } m) m.ShowDone = true; };
        DoneBox.Unchecked += (_, _) => { if (Model is { } m) m.ShowDone = false; };'''),
])
print('ok')
