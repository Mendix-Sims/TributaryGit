Remove-Item -Path build\TributaryGit\*.pdb -Force
Compress-Archive -Path build\TributaryGit -DestinationPath "build\tributarygit_${env:VERSION}.${env:RUNTIME}.zip" -Force