const {test:base,expect}=require('playwright/test');const fs=require('node:fs');const os=require('node:os');const path=require('node:path');const {spawn}=require('node:child_process');const readline=require('node:readline');
const root=path.resolve(__dirname,'../..');
function transport(folder){
 const target=process.env.AtlasTarget||'net10.0';
 // Allow validation beside a running Debug deployment without overwriting its binaries.
const child=spawn('dotnet',[path.join(root,'tests/Checks/bin',process.env.ATLAS_TEST_CONFIGURATION||'Debug',target,'Checks.dll')],{cwd:root,env:{...process.env,DOTNET_hostBuilder__reloadConfigOnChange:"false",DOTNET_USE_POLLING_FILE_WATCHER:"1",ATLAS_TEST_DATA:folder},stdio:['pipe','pipe','pipe']});
 const pending=[];let readyResolve,readyReject;const ready=new Promise((res,rej)=>{readyResolve=res;readyReject=rej;});let errors='';
 child.stderr.on('data',d=>errors+=d.toString());const closed=new Promise(res=>child.on('close',res));
 readline.createInterface({input:child.stdout}).on('line',line=>{if(!line.startsWith('{'))return;let v;try{v=JSON.parse(line);}catch{return;}if(v.ready)readyResolve();else pending.shift()?.resolve(v);});
 child.on('exit',code=>{const err=new Error('Test host exited '+code+' '+errors);readyReject(err);pending.splice(0).forEach(p=>p.reject(err));});
 return {ready,raw:async q=>{await ready;return new Promise((resolve,reject)=>{pending.push({resolve,reject});child.stdin.write(JSON.stringify(q)+'\n');});},stop:async()=>{if(child.exitCode==null){child.stdin.end();}await closed;}};
}
const test=base.extend({atlas:async({},use)=>{const dir=fs.mkdtempSync(path.join(os.tmpdir(),'atlas-contract-'));let io=transport(dir);await io.ready;
 async function raw(q){return io.raw(q);} async function ok(q){const r=await raw(q);expect(r,JSON.stringify(q.op)).toMatchObject({ok:true});return r.value;}
 // Stop the worker before deleting remote test refs so it cannot recreate them during cleanup.
 const atlas={raw,ok,stop:()=>io.stop(),persisted:()=>fs.readFileSync(path.join(dir,"workspace.json"),"utf8"),async restart(rewrite){await io.stop();
   if(rewrite){const file=path.join(dir,"workspace.json"), db=JSON.parse(fs.readFileSync(file,"utf8"));rewrite(db);fs.writeFileSync(file,JSON.stringify(db));}
   io=transport(dir);await io.ready;},
 async setup(plan='Scale'){const email='architect@example.test';await ok({op:'register',email,plan});return ok({op:'session',email});},
 async cmd(s,action,fields={},id=''){return ok({op:'command',session:s,command:{action,fields,id}});},async denied(s,action,fields={},id=''){return raw({op:'command',session:s,command:{action,fields,id}});},
 graph:s=>ok({op:'graph',session:s}),meta:s=>ok({op:'meta',session:s}),
 async http(method,url,body='',headers={}){const v=await ok({op:'http',method,url,body,headers});return {...v,bytes:Buffer.from(v.body,'base64'),text:Buffer.from(v.body,'base64').toString('utf8')};},
 async participant(s,role='Viewer',scopes=''){const email=role.toLowerCase()+'@example.test';const inv=await atlas.cmd(s,'invite',{email,role,landscapes:scopes});const id=await ok({op:'register',email,invite:inv.secret.split('/').pop()});return {...s,user:id};}};
 try{await use(atlas);}finally{await io.stop();fs.rmSync(dir,{recursive:true,force:true});}
}});module.exports={test,expect};

