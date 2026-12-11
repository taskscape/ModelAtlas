const {test, expect} = require('playwright/test');
const {spawn, execFileSync} = require('node:child_process');
const readline = require('node:readline');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

test('administrator connects Git, keeps an offline save visible and signs out to publish it', async ({page}) => {
  test.setTimeout(120000);
  // A separate application and bare remote allow a real outage without interrupting other browser tests.
  const directory = fs.mkdtempSync(path.join(os.tmpdir(),'atlas-git-browser-'));
  const remote = path.join(directory,'remote.git');
  const git = (...args) => execFileSync('git',args,{encoding:'utf8'}).trim();
  git('init','--bare',remote);
  const target = process.env.AtlasTarget || 'net10.0';
  const dll = path.resolve('bin',process.env.ATLAS_TEST_CONFIGURATION || 'Debug',target,'ModelAtlas.dll');
  const app = spawn('dotnet',[dll,'--urls','http://127.0.0.1:0','--DataDirectory',path.join(directory,'data'),
    '--GitRepositories',remote],{stdio:['ignore','pipe','inherit']});
  const closed = new Promise(resolve=>app.once('exit',resolve));
  try {
    const origin = await new Promise((resolve,reject) => {
      const lines = readline.createInterface({input:app.stdout});
      lines.on('line',line=>{const match = line.match(/http:\/\/127\.0\.0\.1:\d+/); if(match) resolve(match[0]);});
      app.once('exit',()=>reject(new Error('The Git browser fixture exited before starting.')));
    });
    await page.goto(origin+'/register');
    await page.getByLabel('Your name').fill('Browser contributor');
    await page.getByLabel('Organization name').fill('Git browser fixture');
    await page.getByLabel('Email address').fill('browser@example.test');
    await page.getByLabel('Password',{exact:true}).fill('Test-password-123');
    await page.getByRole('button',{name:'Create account'}).click();
    // The overview renders before its navigation handlers attach. Wait before following Settings into the Git workflow.
    await expect(page.getByRole('heading',{name:'Overview',exact:true})).toBeVisible();
    await expect(page.locator('html')).toHaveAttribute('data-interactive','true');
    const settings = page.getByRole('navigation').getByRole('link',{name:/Settings$/});
    await settings.click();
    await page.getByRole('button',{name:'Connect Git repository'}).click();
    let form = page.getByRole('dialog');
    await form.getByLabel('Git repository URL').fill(remote);
    await form.getByRole('button',{name:'Save',exact:true}).click();
    await expect(page.getByText('Session branch:',{exact:false})).toContainText('atlas/session-');
    await expect(page.getByText('Pending push',{exact:true})).toHaveCount(0);

    // Rename only the disposable remote. The browser must keep rendering the locally committed edit.
    fs.renameSync(remote,remote+'.offline');
    await page.getByRole('button',{name:'Organization settings',exact:true}).click();
    form = page.getByRole('dialog');
    await form.getByLabel('Name',{exact:true}).fill('Offline organization');
    await form.getByRole('button',{name:'Save',exact:true}).click();
    await expect(page.getByText('Push failed.',{exact:false})).toBeVisible({timeout:20000});
    await page.reload();
    await expect(page.getByText('Pending push',{exact:true})).toBeVisible();
    await expect(page.getByLabel('Organization',{exact:true}).locator('option:checked')).toHaveText('Offline organization');
    fs.renameSync(remote+'.offline',remote);
    await page.getByRole('button',{name:'Sign out'}).click();
    await expect(page.getByRole('heading',{name:'Welcome back'})).toBeVisible();
    await expect.poll(()=>git('-C',remote,'show','main:model-atlas/organization.json'),{timeout:50000}).toContain('Offline organization');
  } finally {
    app.kill();
    await closed;
    fs.rmSync(directory,{recursive:true,force:true});
  }
});
