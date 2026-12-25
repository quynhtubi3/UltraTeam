param([string]$Folder)
$ErrorActionPreference='Stop'
foreach($name in 'A','B'){
    $v=New-Object -ComObject SAPI.SpVoice
    $v.Voice=$v.GetVoices().Item([int]($name -eq 'B'))
    $file=New-Object -ComObject SAPI.SpFileStream
    $file.Format.Type=18
    $file.Open((Join-Path $Folder "$name.wav"),3,$false)
    $v.AudioOutputStream=$file
    try{[void]$v.Speak("This is client $name. Microphone test. One, two, three.")}finally{$file.Close()}
}
