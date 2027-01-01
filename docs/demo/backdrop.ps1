# TV-179: однотонный фон во весь экран под пилюлей, чтобы в кадр не попадали обои и чужие окна. Закрыть: Esc или Stop-Process.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.FormBorderStyle = 'None'; $f.WindowState = 'Maximized'; $f.ShowInTaskbar = $false
$f.BackColor = [System.Drawing.Color]::FromArgb(38, 42, 56)
$f.KeyPreview = $true; $f.Add_KeyDown({ if ($_.KeyCode -eq 'Escape') { $f.Close() } })
[System.Windows.Forms.Application]::Run($f)
