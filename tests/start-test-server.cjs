const {spawn}=require('node:child_process');const fs=require('node:fs');const os=require('node:os');const path=require('node:path');
// Run the same build configuration as the contract test host.
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'atlas-browser-'));const proc=spawn('dotnet',['run','--no-launch-profile','--no-build','--configuration',process.env.ATLAS_TEST_CONFIGURATION||'Debug',...(process.env.AtlasTarget?['-p:AtlasTarget='+process.env.AtlasTarget]:[]),'--','--urls','http://127.0.0.1:5197','--DataDirectory',dir,'--DefaultPlan','Scale'],{stdio:'inherit',env:{...process.env,DOTNET_hostBuilder__reloadConfigOnChange:'false',DOTNET_USE_POLLING_FILE_WATCHER:'1'}});
function stop(){proc.kill('SIGTERM');}process.on('SIGTERM',stop);process.on('SIGINT',stop);proc.on('exit',code=>{fs.rmSync(dir,{recursive:true,force:true});process.exit(code??0);});

