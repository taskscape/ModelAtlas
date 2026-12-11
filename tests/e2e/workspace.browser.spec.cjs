const {test,expect}=require('playwright/test');const {randomUUID}=require('node:crypto');
async function openAccount(page){
 const email='owner-'+randomUUID()+'@example.test';await page.goto('/register');
 await page.getByLabel('Your name').fill('Workspace owner');await page.getByLabel('Organization name').fill('Architecture studio');await page.getByLabel('Email address').fill(email);await page.getByLabel('Password',{exact:true}).fill('Test-password-123');
 await page.getByRole('button',{name:'Create account'}).click();await expect(page.getByRole('heading',{name:'Overview',exact:true})).toBeVisible();await expect(page.locator('html')).toHaveAttribute('data-interactive','true');return email;
}
async function tab(page,name){await page.getByRole('navigation',{name:'Workspace navigation'}).getByRole('link',{name:new RegExp(name+'$')}).click();await expect(page.getByRole('heading',{level:1,name,exact:true})).toBeVisible();}
const button=(page,name)=>page.getByRole('button',{name,exact:true});
// Visibility includes prerendered markup; canvas gestures require its JavaScript handlers to be attached as well.
async function openView(page,name='Commerce context'){await tab(page,'Diagrams');await page.getByRole('link',{name,exact:true}).click();await expect(page.getByRole('heading',{level:1,name,exact:true})).toBeVisible();await expect(page.getByTestId('canvas')).toBeVisible();await expect(page.getByTestId('canvas').locator('svg.map')).toHaveAttribute('data-canvas-ready','true');}
test.beforeEach(async({page})=>{await openAccount(page);});

// Exercise warning review and stale-preview invalidation through the architect's actual import controls.
test('An architect previews a container import and explicitly accepts field loss', async ({page}) => {
  await tab(page,'Diagrams');
  await button(page,'Import diagram source').click();
  const dialog = page.getByRole('dialog',{name:'Import diagram source'});
  const source = 'C4Container\nSystem_Boundary(stock,"Stock control") {\nContainer(app,"Scanner","Go","Records stock","optional tag")\n}';
  await dialog.getByLabel('Name',{exact:true}).fill('Stock containers');
  await dialog.getByLabel('Diagram source',{exact:true}).fill(source);
  await button(dialog,'Preview import').click();
  await expect(dialog).toContainText('Ignored extra Container arguments on app');
  await expect(button(dialog,'Save')).toBeDisabled();
  await dialog.getByLabel('Accept the listed omissions').check();
  await expect(button(dialog,'Save')).toBeEnabled();
  await dialog.getByLabel('Name',{exact:true}).fill('Stock architecture');
  await expect(button(dialog,'Save')).toBeDisabled();
  await button(dialog,'Preview import').click();
  await dialog.getByLabel('Accept the listed omissions').check();
  await button(dialog,'Save').click();
  await expect(page.getByRole('heading',{name:'Stock architecture',level:1})).toBeVisible();
  await expect(page.getByText('Container diagram · Stock control',{exact:true})).toBeVisible();
});
// Follow the same review path as an architect, including resolution and the domain-specific empty state.
test('Overview opens the payment decision and the exact unresolved discussion', async ({page}) => {
  const questions = page.getByRole('region',{name:'Open questions'});
  const payment = 'Which container calls the payment provider to authorize a payment?';
  const decision = 'Delegate payment authorization';
  const row = questions.getByRole('article').filter({hasText:payment});
  await expect(page.getByRole('heading',{level:2}).first()).toHaveText('Open questions');
  await expect(row).toContainText('Commerce context');
  await row.getByRole('link',{name:decision}).click();
  await expect(page.getByLabel('Item details')).toContainText('Use Payment provider to authorize customer payments.');
  await button(page,'Close details').click();
  await tab(page,'Overview');
  await row.getByRole('link',{name:payment}).click();
  const target = page.getByRole('article',{name:payment});
  await expect(target).toBeFocused();
  await expect(target).toBeInViewport();
  await button(target,'Resolve').click();
  await tab(page,'Overview');
  await expect(row).toHaveCount(0);
  await expect(questions.getByRole('link',{name:/What should Storefront show/})).toBeVisible();
  await tab(page,'Settings');
  await button(page,'New domain').click();
  const dialog = page.getByRole('dialog',{name:'New domain'});
  await dialog.getByLabel('Name',{exact:true}).fill('Payments');
  await button(dialog,'Save').click();
  await expect(dialog).toHaveCount(0);
  await tab(page,'Overview');
  await page.getByLabel('Filter domain').selectOption({label:'Payments'});
  await expect(questions).toContainText('No open questions on these diagrams.');
  await expect(questions.getByRole('link')).toHaveCount(0);
  await tab(page,'Diagrams');
  await expect(page.getByRole('columnheader',{name:/Views/})).toBeVisible();
  await expect(page.getByRole('columnheader',{name:/Edits/})).toBeVisible();
});
test('W01 W03 W05 • sign out and return with the same account',async({page})=>{
 await expect(page.getByRole('heading',{name:'Pinned views'})).toBeVisible();await button(page,'Sign out').click();await expect(page.getByRole('heading',{name:'Welcome back'})).toBeVisible();await page.goto('/');await expect(page.getByRole('heading',{name:'Architecture workspace'})).toBeVisible();
});
test('D01 • context/app/component changes the required parent and creates sibling app views',async({page})=>{
 for(const name of ['Order write path','Order read path']){
  await tab(page,'Diagrams');await button(page,'Create diagram').click();const d=page.getByRole('dialog',{name:'Create diagram'});await expect(d.getByLabel('Domain',{exact:true})).toHaveValue('default');
  await d.getByLabel('Diagram type').selectOption('Component');await expect(d.getByLabel('Belongs to').locator('option')).toContainText(['Select…','Storefront','Order service','Orders database']);
  await d.getByLabel('Diagram type').selectOption('App');await d.getByLabel('Name',{exact:true}).fill(name);await d.getByLabel('Belongs to').selectOption('commerce');await button(d,'Save').click();await expect(page.getByRole('heading',{level:1,name})).toBeVisible();
 }await tab(page,'Diagrams');await expect(page.getByRole('row').filter({hasText:'Level 2 · Container'})).toHaveCount(3);
});
test('M02 M03 M04 Q02 Q06 • catalog creation, duplicate validation and combined description/status filters',async({page})=>{
 // Wait for the save to close its drawer, then dismiss the inspector before using the toolbar behind it.
 await tab(page,'Model objects');async function newObject(){await expect(page.getByRole('dialog',{name:'New object'})).toHaveCount(0);const close=button(page,'Close details');if(await close.count())await close.click();await button(page,'New object').click();return page.getByRole('dialog',{name:'New object'});}
 let d=await newObject();await d.getByLabel('Name',{exact:true}).fill('Invoice adapter');await d.getByLabel('Status',{exact:true}).selectOption('Deprecated');await d.getByLabel('Displayed description').fill('Receives invoices');await button(d,'Save').click();
 d=await newObject();await d.getByLabel('Name',{exact:true}).fill('Invoice adapter');await button(d,'Save').click();await expect(d.getByRole('alert')).toContainText('already exists');await button(d,'Cancel').click();
 // Match the controls' accessible names, which exclude option text nested inside their labels.
 await button(page,'Filters').click();await page.getByRole('combobox',{name:'Status',exact:true}).selectOption('Deprecated');await page.getByRole('combobox',{name:'Detailed description',exact:true}).selectOption('Missing');await expect(page.locator('tbody tr')).toHaveCount(1);await expect(page.locator('tbody')).toContainText('Invoice adapter');
 await page.getByRole('combobox',{name:'Displayed description',exact:true}).selectOption('Missing');await expect(page.locator('tbody tr')).toHaveCount(0);
});
test('M05 M06 M07 D02 • remove a placement, re-add it, preview and cancel permanent deletion',async({page})=>{
 await openView(page);await page.locator('[data-object="payments"]').click();await button(page,'Remove from diagram').click();await expect(page.locator('[data-object="payments"]')).toHaveCount(0);
 await button(page,'Add existing object').click();const d=page.getByRole('dialog');await d.getByLabel('Object',{exact:true}).selectOption('payments');await button(d,'Save').click();await expect(page.locator('[data-object="payments"]')).toBeVisible();
 await page.locator('[data-object="commerce"]').click();await button(page,'Delete from model').click();await expect(page.getByRole('dialog')).toContainText('Order processing');await button(page,'Cancel').click();await expect(page.locator('[data-object="commerce"]')).toBeVisible();
});
test('D03 Q03 • drill down, change catalog, inspect the generated model viewer',async({page})=>{
 await openView(page);await page.locator('[data-object="commerce"]').dblclick();await expect(page.getByRole('heading',{level:1,name:'Order processing'})).toBeVisible();
 await tab(page,'Model viewer');await page.getByLabel('Model focus').selectOption('commerce');await expect(page.locator('[data-object="web"]')).toBeVisible();await expect(page.locator('[data-edge="submit"]')).toBeVisible();await expect(button(page,'Connect objects')).toHaveCount(0);
});
test('Q01 Q02 Q04 • keyboard search opens a connection, dependency view counts direct peers',async({page})=>{
 await page.keyboard.press('Control+k');const d=page.getByRole('dialog',{name:'Workspace search'});await d.getByLabel('Global search').fill('Authorizes payment');await d.getByRole('button',{name:/Authorizes payment/}).click();await expect(page.getByLabel('Item details')).toContainText('Commerce platform → Payment provider');
 // The UI uses a singular label for one connection; keep the assertion aligned with the actual count grammar.
 await tab(page,'Dependencies');await page.getByLabel('Object of focus').selectOption('commerce');await expect(page.getByText('Incoming dependencies',{exact:true})).toBeVisible();await expect(page.getByText('Outgoing dependencies',{exact:true})).toBeVisible();await expect(page.getByText('1 direct connection',{exact:true})).toHaveCount(2);
});
test('Q05 F01 F02 F05 F06 • flow catalog, playback, jump, reverse navigation and export',async({page})=>{
 await tab(page,'Flows');await expect(page.locator('tbody tr').first()).toContainText('Order processing');await button(page,'Checkout').click();const player=page.getByLabel('Flow player');await expect(player).toContainText('Checkout begins');await button(player,'Next').click();await expect(player).toContainText('Storefront → Order service');await expect(page.locator('[data-edge="submit"]')).toHaveClass(/active/);
 await player.getByLabel('Jump to step').selectOption('3');await expect(player).toContainText('Order recorded');await button(player,'Back').click();await expect(player).toContainText('Write order');await button(player,'Restart').click();await expect(player).toContainText('Checkout begins');await expect(page.getByRole('link',{name:'Export mermaid'})).toHaveAttribute('href',/mermaid.*checkout/);
});
test('C01 • two browser pages synchronize edits and a refresh retains them',async({page,context})=>{
 await openView(page);const second=await context.newPage();await second.goto(page.url());await expect(second.locator('html')).toHaveAttribute('data-interactive','true');
 await page.locator('[data-object="payments"]').click();await button(page,'Edit object').click();const form=page.getByRole('dialog');await form.getByLabel('Name',{exact:true}).fill('Clearing partner');await button(form,'Save').click();
 await expect(second.locator('[data-object="payments"]')).toHaveAttribute('aria-label','Clearing partner');await second.reload();await expect(second.locator('[data-object="payments"]')).toHaveAttribute('aria-label','Clearing partner');
});
test('C02 C03 • pin question, reply, resolve, search mentions and reopen',async({page})=>{
 await openView(page);await button(page,'Add comment').click();let d=page.getByRole('dialog');await d.getByLabel('Comment',{exact:true}).fill('@Workspace owner Check boundary');await button(d,'Save').click();
 // Follow this reader's thread independently of the open payment question supplied in the example.
 const thread=page.locator('.discussion').filter({hasText:'Check boundary'});
 await button(thread,'Reply').click();d=page.getByRole('dialog');await d.getByLabel('Reply',{exact:true}).fill('Confirmed');await button(d,'Save').click();await expect(thread).toContainText('Confirmed');await button(thread,'Resolve').click();await expect(thread).toHaveCount(0);
 await page.getByLabel('Show threads').selectOption('Mentions');await expect(thread).toContainText('Check boundary');await page.getByLabel('Show threads').selectOption('Resolved');await button(thread,'Reopen').click();await page.getByLabel('Show threads').selectOption('Open');await expect(thread).toContainText('Confirmed');
});
test('C04 C05 C06 • isolated password-protected share and immediate revocation',async({page,browser})=>{
 await openView(page);await button(page,'Share').click();const d=page.getByRole('dialog');await d.getByLabel('Access',{exact:true}).selectOption('Password');await d.getByLabel('Link password').fill('reader-secret');await button(d,'Create link').click();const url=await page.getByLabel('Generated value').inputValue();
 const guest=await browser.newContext();try{const p=await guest.newPage();await p.goto(url);await p.getByLabel('Link password').fill('reader-secret');await button(p,'Open diagram').click();await expect(p.getByText('Read-only view')).toBeVisible();await expect(p.getByRole('heading',{name:'Discussion'})).toHaveCount(0);await expect(p.getByLabel('Shared diagram',{exact:true})).toHaveCount(0);
 await tab(page,'Settings');await button(page,'Revoke link').click();await p.reload();await expect(p.getByRole('heading',{name:'Shared view unavailable'})).toBeVisible();}finally{await guest.close();}
});
test('V01 V02 V03 V05 • isolated draft changes appear on latest only after reviewed merge',async({page})=>{
 await tab(page,'Drafts');await button(page,'New draft').click();let d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Order redesign');await button(d,'Save').click();await expect(page.getByLabel('Working version')).not.toHaveValue('latest');
 await tab(page,'Model objects');await button(page,'New object').click();d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Mobile client');await expect(d.getByLabel('Status',{exact:true})).toHaveValue('Future');await button(d,'Save').click();
 await page.getByLabel('Working version').selectOption('latest');await tab(page,'Model objects');await expect(button(page,'Mobile client')).toHaveCount(0);
 await tab(page,'Drafts');await button(page,'Order redesign').click();await button(page,'Merge draft').click();await expect(page.getByRole('dialog')).toContainText('Added Mobile client');await button(page.getByRole('dialog'),'Merge changes').click();
 await tab(page,'Model objects');await expect(button(page,'Mobile client')).toBeVisible();await tab(page,'Versions');await expect(page.locator('tbody')).toContainText('Merged Order redesign');
});
test('G03 G04 G05 • decision register finalizes and exposes evidence',async({page})=>{
 await tab(page,'Decision records');await button(page,'New decision').click();const d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Managed PostgreSQL');await d.getByLabel('Decision status').selectOption('Approved');// Exercise the searchable model picker and external link field independently.
 await d.getByLabel('Find a target').fill('Order processing');await d.getByLabel('Add related target').selectOption('apps');
 await d.getByLabel('Web link',{exact:true}).fill('https://example.test/architecture');await button(d,'Add web link').click();await button(d,'Save').click();await button(page,'Managed PostgreSQL').click();
 await expect(page.getByLabel('Item details')).toContainText('Approved');await expect(button(page,'Edit decision')).toHaveCount(0);await expect(page.getByRole('link',{name:'https://example.test/architecture'})).toBeVisible();
});
test('X01 X02 X03 • upload real JSON, inspect imported data and download the catalog',async({page})=>{
 // File selection completes before Blazor finishes reading the stream; wait for its required payload field before submitting.
 await tab(page,'Model objects');await button(page,'Import model').click();const d=page.getByRole('dialog');await d.locator('input[type=file]').setInputFiles({name:'inventory.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify({modelObjects:[{id:'ext',name:'Partner system',type:'system'}]}))});await expect(d.getByLabel('Import JSON or YAML',{exact:true})).toHaveValue(/Partner system/);await button(d,'Import model').click();await expect(button(page,'Partner system')).toBeVisible();
 await tab(page,'Export');const download=page.waitForEvent('download');await page.getByRole('link',{name:/OBJECTS.CSV/}).click();expect((await download).suggestedFilename()).toContain('objects.csv');
});

// Open the actual downloaded file without connectivity, as a reviewer outside ModelAtlas would.
test('A reader can follow the saved commerce brief offline from checkout to its decision', async ({page, browser}, testInfo) => {
  const {pathToFileURL} = require('node:url');
  await tab(page, 'Versions');
  await button(page, 'Create version').click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name', {exact:true}).fill('Commerce review');
  await dialog.getByLabel('Version notes').fill('Payment boundary review');
  await button(dialog, 'Save').click();
  await page.getByLabel('Working version').selectOption({label:'Version · Commerce review'});
  await expect(page.getByText('Read-only snapshot')).toBeVisible();
  await tab(page, 'Export');
  await page.getByLabel('Contents').selectOption('commerce');
  const pending = page.waitForEvent('download');
  await page.getByRole('link', {name:'Download C4 system brief (HTML)'}).click();
  const attachment = await pending;
  const file = testInfo.outputPath(attachment.suggestedFilename());
  await attachment.saveAs(file);
  const reader = await browser.newContext({offline:true, javaScriptEnabled:false});
  try {
    const brief = await reader.newPage();
    await brief.goto(pathToFileURL(file).href);
    await expect(brief.getByRole('heading', {level:1})).toHaveText('Commerce platform — C4 system brief');
    await expect(brief.getByText(/Snapshot · Commerce review/)).toBeVisible();
    const figures = brief.locator('figure');
    await expect(figures).toHaveCount(2);
    for (const [index, title] of ['System context diagram', 'Container diagram'].entries()) {
      const figure = figures.nth(index);
      await expect(figure.getByRole('img', {name:new RegExp(title + ' for Commerce platform')})).toBeVisible();
      await expect(figure.locator('svg > text').first()).toContainText(title);
      await expect(figure.getByText(/Key · Solid border/)).toBeVisible();
      // Check the drawn arrows and their local definitions, not just the prose equivalents.
      const paths = figure.locator('path[marker-end]');
      await expect(paths).toHaveCount(2);
      const marker = await figure.locator('marker').getAttribute('id');
      await expect(paths.first()).toHaveAttribute('marker-end', 'url(#' + marker + ')');
    }
    await expect(figures.first().getByText('Commerce platform → Payment provider', {exact:false})).toBeVisible();
    await expect(figures.nth(1).locator('svg text').filter({hasText:'Container · Data store'})).toBeVisible();
    const checkout = brief.locator('article').filter({has:brief.getByRole('heading', {name:'Checkout', exact:true})});
    await expect(checkout.locator('ol > li')).toHaveText([
      'Checkout begins · Introduction', 'Submit basket · Storefront → Order service · Submits order',
      'Write order · Order service → Orders database · Persists order', 'Order recorded · Conclusion'
    ]);
    // Trace an actual message to the model relationship and on to its recorded rationale.
    await checkout.getByRole('link', {name:'Persists order'}).click();
    await brief.locator('li:target').getByRole('link', {name:'Keep order writes in Order service'}).click();
    const decision = brief.locator('article:target');
    await expect(decision.getByText('Approved', {exact:true})).toBeVisible();
    await expect(decision.getByText(/Order service owns the write to Orders database/)).toBeVisible();
    await decision.getByRole('link', {name:'Order service', exact:true}).click();
    await expect(brief.locator('li:target')).toContainText('Owner · Commerce engineering');
    // The context-level choice and both unanswered questions survive publication alongside the checkout rationale.
    await expect(brief.getByRole('heading', {name:'Delegate payment authorization'})).toBeVisible();
    await expect(brief.getByText(/Which container calls the payment provider to authorize a payment/)).toBeVisible();
    await expect(brief.getByText(/What should Storefront show if Order service cannot persist an order/)).toBeVisible();
  } finally { await reader.close(); }
});

async function apiFor(page){
 await tab(page,'Settings');await button(page,'Create API key').click();const d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Browser fixture');await d.getByLabel('Allow model writes').check();await button(d,'Save').click();
 // Exercise the same versioned command route for published and draft fixtures.
 const secret=await page.getByLabel('Generated value').inputValue(),land=new URL(page.url()).searchParams.get('land');
 return async(action,fields,id='',version='latest')=>{const r=await page.request.post('/v1/landscapes/'+land+'/versions/'+version+'/commands',{headers:{Authorization:'Bearer '+secret},data:{action,fields,id}});expect(r.ok(),await r.text()).toBe(true);return r.json();};
}
test('F03 F04 F05 • choose an alternate path, follow another flow, return and select the other path',async({page})=>{
 const add=await apiFor(page);const f=await add('flow',{name:'Resilience paths',diagram:'apps'});const group=await add('step',{flow:f.id,name:'Result',type:'Alternate'});
 await add('step',{flow:f.id,name:'Use checkout',type:'Go to flow',ref:'checkout',branch:group.id,path:'Success'});
 await add('step',{flow:f.id,name:'Show explanation',type:'Information',detail:'Ask the customer to retry',branch:group.id,path:'Failure'});
 await tab(page,'Flows');await button(page,'Resilience paths').click();const player=page.getByLabel('Flow player');await button(player,'Success').click();await button(player,'Open linked flow').click();await expect(player).toContainText('Checkout begins');await button(player,'Return to calling flow').click();await expect(player).toContainText('Use checkout');await button(player,'Restart').click();await button(player,'Failure').click();await expect(player).toContainText('Ask the customer to retry');
});
test('D04 D07 • draw an edge, reuse the existing relationship and drag its endpoint',async({page})=>{
 await openView(page);const port=page.locator('[data-port="customer"]'),receiver=page.locator('[data-object="commerce"] .node-body');
 await port.dragTo(receiver);await button(page,'Reuse Places an order').click();await expect(page.locator('[data-edge="shop"]')).toHaveCount(1);
 const endpoint=page.locator('[data-edge="shop"] [data-endpoint="to"]');await endpoint.dragTo(page.locator('[data-object="payments"] .node-body'));
 const form=page.getByRole('dialog',{name:'Change endpoint'});await expect(form.getByLabel('Receiver')).toHaveValue('payments');await form.getByLabel('Endpoint change').selectOption('New connection');await button(form,'Save').click();
 await tab(page,'Model connections');await expect(page.locator('tbody tr').filter({hasText:'Places an order'})).toHaveCount(2);
});
test('W02 C07 G07 • invited viewer opens export, participates in discussions and cannot edit objects',async({page,browser})=>{
 await tab(page,'Settings');await button(page,'Invite member').click();let d=page.getByRole('dialog');const mail='reader-'+randomUUID()+'@example.test';await d.getByLabel('Email address').fill(mail);await d.getByLabel('Seat',{exact:true}).selectOption('Viewer');await button(d,'Create invitation').click();const url=await page.getByLabel('Generated value').inputValue();
 const guest=await browser.newContext();try{const p=await guest.newPage();await p.goto(url+'?mode=register');await p.getByLabel('Your name').fill('Review participant');await p.getByLabel('Email address').fill(mail);await p.getByLabel('Password',{exact:true}).fill('Test-password-123');await button(p,'Create account').click();await expect(p.locator('html')).toHaveAttribute('data-interactive','true');
 await tab(p,'Model objects');await expect(button(p,'New object')).toHaveCount(0);await tab(p,'Export');await expect(p.getByRole('link',{name:/OBJECTS.CSV/})).toBeVisible();await openView(p);await expect(button(p,'Add comment')).toBeVisible();await expect(button(p,'Connect objects')).toHaveCount(0);}finally{await guest.close();}
});
test('W01 W04 W06 • duplicate a landscape, preview a domain move and preserve the original',async({page})=>{
 await tab(page,'Settings');await button(page,'New landscape').click();let d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Simulation');await d.getByLabel('Duplicate current landscape').check();await button(d,'Save').click();await expect(page.getByLabel('Landscape',{exact:true}).locator('option:checked')).toHaveText('Simulation');
 await tab(page,'Settings');await button(page,'New domain').click();d=page.getByRole('dialog');await d.getByLabel('Name',{exact:true}).fill('Operations');await button(d,'Save').click();await openView(page);
 await page.locator('[data-object="commerce"]').click();await button(page,'Edit object').click();d=page.getByRole('dialog');await d.getByLabel('Domain',{exact:true}).selectOption({label:'Operations'});await expect(d.locator('.notice')).toContainText('Order processing');await d.getByLabel('Name',{exact:true}).fill('Simulation boundary');await button(d,'Save').click();
 await page.getByLabel('Landscape',{exact:true}).selectOption({label:'Commerce landscape'});await openView(page);await expect(page.locator('[data-object="commerce"]')).toHaveAttribute('aria-label','Commerce platform');
});
test('D03 • diagram names and open icons navigate before Blazor starts',async({page,browser})=>{
 const reader=await browser.newContext({javaScriptEnabled:false,storageState:await page.context().storageState()});
 try {
  await tab(page,'Diagrams');
  const catalog=await reader.newPage();
  await catalog.goto(page.url());
  const name=catalog.getByRole('link',{name:'Commerce context',exact:true});
  const icon=catalog.getByRole('link',{name:'Open Commerce context',exact:true});
  expect(await name.getAttribute('href')).toBe(await icon.getAttribute('href'));
  await name.click();
  await expect(catalog.getByRole('heading',{level:1,name:'Commerce context',exact:true})).toBeVisible();
  await expect(catalog.getByTestId('canvas').locator('[data-object="commerce"]')).toBeVisible();
  await catalog.goBack();
  await catalog.getByRole('link',{name:'Open Order processing',exact:true}).click();
  await expect(catalog.getByRole('heading',{level:1,name:'Order processing',exact:true})).toBeVisible();
  await expect(catalog.getByTestId('canvas').locator('[data-object="orders"]')).toBeVisible();
 } finally {await reader.close();}
});

test('Q02 • expand C4 objects, create nested components and find them in context', async ({page}) => {
  await tab(page, 'Model objects');
  const catalog = page.locator('table.catalog');
  const commerce = 'Commerce platform';
  const store = 'Orders database';
  const app = 'Order service';
  const name = 'Order line persistence';

  await expect(button(catalog, store)).toHaveCount(0);
  await button(catalog, 'Expand ' + commerce).click();
  await expect(button(catalog, store)).toBeVisible();
  await expect(page.getByLabel('Item details')).toHaveCount(0);
  await button(catalog, 'Expand ' + store).click();
  await button(catalog, 'Add component').click();
  const form = page.getByRole('dialog', {name:'Add component'});
  await expect(form.getByLabel('Object type')).toHaveValue('Component');
  await expect(form.getByLabel('Belongs to')).toHaveValue('db');
  await form.getByLabel('Name', {exact:true}).fill(name);
  await button(form, 'Save').click();
  await expect(button(catalog, name)).toBeVisible();
  const systemRow = catalog.getByRole('row').filter({has:button(page, commerce)});
  await expect(systemRow.getByRole('cell').nth(4)).toHaveText('1');
  await page.reload();
  await expect(button(catalog, name)).toBeVisible();
  await button(catalog, name).click();
  await expect(page.getByLabel('Item details')).toContainText('Parent · Orders database');
  await button(page, 'Close details').click();
  await button(catalog, 'Collapse ' + commerce).click({modifiers:['Shift']});
  await expect(button(catalog, store)).toHaveCount(0);

  const search = page.getByLabel('Search catalog');
  await search.fill(name);
  await expect(button(catalog, commerce)).toBeVisible();
  await expect(button(catalog, store)).toBeVisible();
  await expect(button(catalog, name)).toBeVisible();
  await expect(button(catalog, app)).toHaveCount(0);
  await expect(page.locator('.list-count')).toHaveText('Total objects: 1/7');
  await search.clear();
  await expect(button(catalog, store)).toHaveCount(0);
  await button(catalog, 'Expand ' + commerce).click({modifiers:['Shift']});
  await expect(button(catalog, name)).toBeVisible();

  await button(catalog, 'Object name').click();
  await expect(catalog.locator('button.rowname')).toHaveText(
    [commerce, app, store, name, 'Storefront', 'Customer', 'Payment provider']);
  await expect(button(catalog, 'Expand ' + name)).toHaveCount(0);
});

test('D03 • canvas magnifier navigates, creates owned diagrams and offers alternative views', async ({page}) => {
  await openView(page);
  await button(page, 'Zoom into Commerce platform').click();
  await expect(page.getByRole('heading', {level:1, name:'Order processing'})).toBeVisible();

  const zoom = button(page, 'Zoom into Orders database');
  await zoom.focus();
  await zoom.press('Enter');
  const choices = page.getByRole('dialog', {name:'Diagrams for Orders database'});
  await expect(choices).toContainText('Level 3 · Component diagrams');
  await expect(choices).toContainText('No component diagrams');
  await button(choices, 'New diagram').click();
  const heading = name => page.getByRole('heading', {level:1, name, exact:true});
  await expect(heading('Orders database Component Diagram')).toBeVisible();
  const firstUrl = page.url();
  await page.reload();
  await expect(heading('Orders database Component Diagram')).toBeVisible();
  await button(page, '↑ Order processing').click();
  await button(page, 'Choose diagrams for Orders database (1)').click();
  await button(choices, 'New diagram').click();
  await expect(heading('Orders database Component Diagram (2)')).toBeVisible();
  await page.goBack();
  await expect(heading('Order processing')).toBeVisible();
  // History can replace the canvas beneath a stationary pointer; wait for wiring and generate a fresh hover event.
  await expect(page.getByTestId('canvas').locator('svg.map')).toHaveAttribute('data-canvas-ready','true');
  await page.mouse.move(0,0);
  await zoom.hover();
  await expect(choices).toBeVisible();
  await button(choices, 'Orders database Component Diagram (2)').click();
  await expect(heading('Orders database Component Diagram (2)')).toBeVisible();
  await button(page, '↑ Order processing').click();
  await zoom.click();
  await expect(page).toHaveURL(firstUrl);
});

test('Authors place and find objects on a zoomed canvas and reuse a lower-level relationship', async ({page}) => {
  await openView(page);
  const canvas = page.getByTestId('canvas'), map = canvas.locator('.map');
  await button(canvas,'Zoom in').click();
  await expect(canvas.getByLabel('Canvas zoom')).toHaveText('125%');
  const origin = {x:90, y:80};
  await map.dblclick({position:origin});
  const picker = page.getByRole('dialog',{name:'Diagram objects'});
  await button(picker,'Create system').click();
  const form = page.getByRole('dialog',{name:'New system'});
  await form.getByLabel('Name',{exact:true}).fill('Fulfilment');
  await button(form,'Save').click();
  await expect(canvas.getByRole('group',{name:'Fulfilment',exact:true})).toBeVisible();
  await button(canvas,'Fit diagram').click();
  await expect(canvas.getByLabel('Canvas zoom')).toHaveText('100%');

  await button(canvas,'Add or find objects').click();
  await picker.getByLabel('Search diagram objects').fill('Fulfilment');
  await picker.getByRole('button',{name:/Fulfilment.*On diagram/}).click();
  await expect(page.getByLabel('Item details')).toContainText('Fulfilment');
  await button(page,'Close details').click();
  await button(page,'Connect objects').click();
  const edgeForm = page.getByRole('dialog',{name:'Connect objects'});
  await edgeForm.getByLabel('Name',{exact:true}).fill('Captures funds');
  await edgeForm.getByLabel('Sender').selectOption('web');
  await edgeForm.getByLabel('Receiver').selectOption('payments');
  await edgeForm.getByLabel('Show in diagram').selectOption('');
  await button(edgeForm,'Save').click();
  // Connection saves open an inspector, which must be closed before dragging controls underneath it.
  await expect(edgeForm).toHaveCount(0);
  await button(page,'Close details').click();
  await button(canvas,'Fit diagram').click();
  await canvas.locator('[data-port="commerce"]').dragTo(canvas.locator('[data-object="payments"] .node-body'));
  await button(page,'Reuse Captures funds').click();
  await expect(canvas.locator('[data-edge]').filter({hasText:'Captures funds'})).toHaveCount(1);

  await tab(page,'Diagrams');
  await button(page,'Duplicate Commerce context').click();
  const duplicate = page.getByRole('dialog',{name:'Duplicate diagram'});
  await duplicate.getByLabel('Name',{exact:true}).fill('Commerce review');
  await button(duplicate,'Save').click();
  await expect(page.getByRole('heading',{name:'Commerce review',exact:true})).toBeVisible();
  await expect(canvas.getByRole('group',{name:'Fulfilment',exact:true})).toBeVisible();
});

test('Connection inventory combines endpoint and usage filters and edits only visible selections', async ({page}) => {
  await tab(page,'Model connections');
  await page.getByLabel('Select visible connections').check();
  await button(page,'Filters').click();
  await page.getByRole('combobox',{name:'Sender',exact:true}).selectOption('web');
  await page.getByLabel('Diagram usage').selectOption('In a flow');
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await button(page,'Edit selected (1)').click();
  const dialog = page.getByRole('dialog',{name:'Edit 1 connection'});
  await dialog.getByLabel('Set status').selectOption('Deprecated');
  await button(dialog,'Save').click();
  await button(page,'Clear filters').click();
  await button(page,'Filters').click();
  await page.getByRole('combobox',{name:'Status',exact:true}).selectOption('Deprecated');
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await expect(page.locator('tbody')).toContainText('Submits order');
});

test('Canvas selection, a group drag, edit history and bulk metadata work together',async({page})=>{
  await openView(page);
  const nodes=page.locator('svg.map g[data-object]');
  const customer=nodes.filter({has:page.getByRole('button',{name:'Customer',exact:true})});
  const system=nodes.filter({has:page.getByRole('button',{name:'Commerce platform',exact:true})});
  await customer.click({modifiers:['Shift']});
  await system.click({modifiers:['Shift']});
  await expect(page.getByText('2 selected',{exact:true})).toBeVisible();
  // Use the scaled node body, since fixed pixel offsets can land on the canvas background at a smaller fit scale.
  const box=await customer.locator('.node-body').boundingBox();
  const start={x:box.x+box.width*.3,y:box.y+box.height*.4};
  await page.mouse.move(start.x,start.y); await page.mouse.down();
  await page.mouse.move(start.x+25,start.y+30,{steps:5}); await page.mouse.up();
  await expect(customer).not.toHaveAttribute('data-model-x','45');
  const moved=await customer.getAttribute('data-model-x');
  await page.keyboard.press('Control+z');
  await expect(customer).toHaveAttribute('data-model-x','45');
  await expect(system).toHaveAttribute('data-model-x','300');
  await page.keyboard.press('Control+Shift+z');
  await expect(customer).toHaveAttribute('data-model-x',moved);
  await button(page,'Edit selected objects').click();
  const form=page.getByRole('dialog',{name:'Edit selected objects (2)'});
  await form.getByLabel('Set status').selectOption('Deprecated'); await button(form,'Save').click();
  await expect(page.getByRole('status').filter({hasText:'Updated 2 selected objects'})).toBeVisible();
  await page.reload(); await expect(button(page,'Undo diagram edit')).toBeEnabled();
  await button(page,'Undo diagram edit').click();
  await customer.click();
  await expect(page.getByLabel('Item details')).toContainText('Actor · Live');
});

test('An author can edit a new object, rewire a dependency and update the active flow step in place',async({page})=>{
  await openView(page);
  const dialog=page.getByRole('dialog'), inspector=page.getByRole('complementary',{name:'Item details'});
  await button(page,'New object').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Reconciliation');
  await button(dialog,'Save').click();
  await button(inspector,'Edit object').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Reconciliation system');
  await button(dialog,'Save').click();
  await button(inspector,'View dependencies').click();
  await button(page,'Add outgoing').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Reconciles payments');
  await dialog.getByRole('combobox',{name:'Receiver',exact:true}).selectOption('payments');
  await dialog.getByRole('combobox',{name:'Show in diagram'}).selectOption('context');
  await button(dialog,'Save').click();
  await button(inspector,'Edit connection').click();
  await dialog.getByRole('combobox',{name:'Receiver',exact:true}).selectOption({label:'Reconciliation system'});
  await button(dialog,'Save').click();
  await button(inspector,'Commerce context').click();
  await expect(page.getByTestId('canvas').getByRole('button',{name:'Reconciles payments'})).toBeVisible();
  await page.getByText('View actions',{exact:true}).click();
  // The graph toolbar also offers New flow; target the action menu that this scenario just opened.
  await button(page.locator('.view-actions[open]'),'New flow').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Reconciliation run');
  await button(dialog,'Save').click();
  await button(page,'Add step').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Retry report');
  await dialog.getByRole('combobox',{name:'Filter by sender'}).selectOption({label:'Reconciliation system'});
  await expect(dialog.getByRole('combobox',{name:'Relationship'})).not.toHaveValue('');
  await button(dialog,'Save').click();
  const player=page.getByLabel('Flow player');
  await button(player,'Edit current step').click();
  await dialog.getByLabel('Name',{exact:true}).fill('Retry billing report');
  await button(dialog,'Save').click();
  await button(page,'Duplicate').click();
  await button(player,'Next').click();
  await button(page.locator('ol.steps li').last(),'Remove').click();
  await expect(player).toContainText('1 of 1');
  await page.reload();
  await expect(player.getByRole('heading',{name:'Retry billing report'})).toBeVisible();
  await expect(page.getByTestId('canvas').getByRole('button',{name:'Reconciles payments'})).toBeVisible();
});

test('Dragging a flow step keeps playback on the same step after its position changes', async ({page})=>{
  await tab(page,'Flows');
  await button(page,'Checkout').click();
  const list=page.getByRole('list',{name:'Flow steps'});
  const rows=list.locator('li');
  await page.getByLabel('Jump to step').selectOption('1');
  const source=rows.nth(1).getByTitle('Drag to reorder');
  await source.scrollIntoViewIfNeeded();
  const grip=await source.boundingBox(), target=await rows.first().boundingBox();
  await page.mouse.move(grip.x+grip.width/2,grip.y+grip.height/2);
  await page.mouse.down();
  await page.mouse.move(target.x+45,target.y+target.height/2,{steps:10});
  await page.mouse.up();
  await expect(rows.first()).toContainText('Submit basket');
  await expect(page.getByLabel('Flow player')).toContainText('1 of 4');
  await page.reload();
  await expect(rows.first()).toContainText('Submit basket');
});

test('Review generated connections, descend C4 levels and return through browser history',async({page})=>{
  const add=await apiFor(page);
  await add('connection',{name:'Storefront authorizes card',from:'web',to:'payments'});
  await tab(page,'Model viewer');
  await expect(page.locator('[data-object="web"]')).toHaveCount(0);
  const links=page.getByRole('button',{name:'2 connections from Commerce platform to Payment provider'});
  await links.focus();
  await links.press('Enter');
  const inspector=page.getByLabel('Connection details');
  await expect(inspector).toContainText('Authorizes payment');
  await expect(inspector).toContainText('Lower-level');
  await expect(inspector.getByRole('link',{name:'Commerce context'})).toBeVisible();
  await button(inspector,'Close details').click();
  await button(page,'Explore inside Commerce platform').click();
  await expect(page.locator('[data-object="web"]')).toBeVisible();
  await expect(page.getByRole('navigation',{name:'Model hierarchy'})).toContainText('Commerce platform');
  await page.goBack();
  await expect(page.locator('[data-object="web"]')).toHaveCount(0);
  await expect(links).toBeVisible();
});

test('Pin, focus, hide and reveal tags without moving objects or altering the flow',async({page})=>{
  const add=await apiFor(page);
  const tag=await add('taxonomy',{name:'Critical',kind:'Tag',group:'Review',color:'#cc3344'});
  await add('object',{name:'Storefront',tags:tag.id},'web');
  await openView(page,'Order processing');
  const node=page.locator('[data-object="web"]');
  const position=await node.getAttribute('transform');
  await button(page,'Tags').click();
  await button(page,'Pin Critical').click();
  await expect(node.locator('.node-tag')).toHaveAttribute('fill','#cc3344');
  await button(page,'Focus on Critical').click();
  await expect(page.locator('[data-object="db"]')).toHaveCount(0);
  await expect(page.locator('[data-object="orders"]')).toHaveClass(/dim/);
  await button(page,'Hide Critical').click();
  await expect(node).toHaveCount(0);
  await expect(page.locator('[data-edge="submit"]')).toHaveCount(0);
  await button(page,'Add or find objects').click();
  await page.getByRole('button',{name:/Storefront.*Reveal hidden object/}).click();
  await expect(node).toHaveAttribute('transform',position);
  await expect(page.locator('[data-edge="submit"]')).toBeVisible();
  await button(page,'Close details').click();
  await button(page,'▶ Checkout').click();
  await expect(page.getByLabel('Flow player')).toContainText('Checkout begins');
});

test('Opening a draft from a diagram keeps its context and shows the original layout on demand',async({page})=>{
  await openView(page);
  await button(page,'New draft').click();
  const dialog=page.getByRole('dialog',{name:'New draft'});
  await dialog.getByLabel('Name',{exact:true}).fill('Architecture review');
  await button(dialog,'Save').click();
  await expect(page.getByRole('heading',{level:1,name:'Commerce context'})).toBeVisible();
  await page.getByText('Review diagram changes (0)',{exact:true}).click();
  await button(page,'View starting diagram').click();
  await expect(page.getByRole('region',{name:'Starting diagram'}).locator('[data-object="commerce"]')).toBeVisible();
});

test('Review links open the affected checkout message, decision and owner in the proposed version', async ({page}) => {
  const command = await apiFor(page);
  // The target message lives on the non-default path. An index into default playback would open the wrong step.
  const group = await command('step',{flow:'checkout',type:'Alternate',name:'Storage outcome'});
  await command('step',{flow:'checkout',type:'Information',name:'Completed',branch:group.id,path:'Success'});
  const retry = await command('step',{flow:'checkout',type:'Message',name:'Retry write',ref:'save',branch:group.id,path:'Retry'});
  await openView(page,'Order processing');
  await button(page,'New draft').click();
  const dialog = page.getByRole('dialog',{name:'New draft'});
  await dialog.getByLabel('Name',{exact:true}).fill('Review data direction');
  await button(dialog,'Save').click();
  await expect(page.getByText('Review diagram changes (0)',{exact:true})).toBeVisible();
  const version = await page.getByLabel('Working version').inputValue();
  await command('connection',{name:'Persists order',from:'db',to:'orders'},'save',version);
  await page.getByText('Review diagram changes (1)',{exact:true}).click();
  const impact = page.getByRole('region',{name:'Relationship impact'});
  await expect(impact.getByRole('row',{name:'Sender Order service Orders database'})).toBeVisible();
  const step = impact.getByRole('link',{name:/Checkout · Step 7 · Retry write/});
  await expect(step).toHaveAttribute('href',new RegExp('step='+retry.id+'$'));
  const decision = await impact.getByRole('link',{name:'Keep order writes in Order service'}).getAttribute('href');
  const owner = await impact.getByRole('link',{name:'Commerce engineering'}).getAttribute('href');
  await step.click();
  await expect(page.getByLabel('Flow player').getByRole('heading',{name:'Retry write'})).toBeVisible();
  await expect(page.getByLabel('Flow player')).toContainText('Orders database → Order service');
  for (const [url, name] of [[decision,'Keep order writes in Order service'],[owner,'Commerce engineering']]) {
    await page.goto(url);
    await expect(page.getByLabel('Working version')).toHaveValue(version);
    await expect(page.getByLabel('Item details')).toContainText(name);
  }
});

test('Organize a diagram, fold its group, filter activity and return to the same report',async({page})=>{
  await tab(page,'Diagrams');
  await button(page,'Organize Commerce context').click();
  const dialog=page.getByRole('dialog',{name:'Organize diagram'});
  await dialog.getByLabel('Diagram group').selectOption({label:'Create a new group…'});
  await dialog.getByLabel('New group name').fill('Review diagrams');
  await button(dialog,'Save').click();
  const context=page.getByRole('row').filter({has:page.getByRole('link',{name:'Commerce context',exact:true})});
  await expect(context.getByRole('cell',{name:'Review diagrams',exact:true})).toBeVisible();
  await page.getByLabel('Group rows').check();
  await button(page,'Review diagrams (1)').click();
  await expect(context).toHaveCount(0);
  await button(page,'Review diagrams (1)').click();
  // The catalog's visible selector is labeled Groups; the former Catalog group label is no longer rendered.
  await page.getByRole('combobox',{name:'Groups',exact:true}).selectOption({label:'Review diagrams'});
  await page.getByLabel('Activity period').selectOption('Yesterday');
  await expect(context.getByRole('cell').nth(7)).toHaveText('0');
  await page.getByLabel('Activity period').selectOption('Today');
  await expect(context.getByRole('cell').nth(7)).toHaveText('1');
  await context.getByRole('link',{name:'Commerce context',exact:true}).click();
  await expect(page.getByTestId('canvas')).toBeVisible();
  await page.goBack();
  await expect(page.getByLabel('Activity period')).toHaveValue('Today');
  await expect(context.getByRole('cell').nth(6)).toHaveText('1');
});

test('History actions open the saved field values after a model object is deleted', async ({page}) => {
  await tab(page,'Model objects');
  await button(page,'New object').click();
  let dialog = page.getByRole('dialog',{name:'New object'});
  await dialog.getByLabel('Name',{exact:true}).fill('Ledger adapter');
  await button(dialog,'Save').click();
  const inspector = page.getByLabel('Item details');
  await button(inspector,'Edit object').click();
  dialog = page.getByRole('dialog',{name:'Edit object'});
  await dialog.getByLabel('Name',{exact:true}).fill('Settlement adapter');
  await button(dialog,'Save').click();
  await expect(inspector.getByRole('heading',{name:'Settlement adapter'})).toBeVisible();
  await button(inspector,'Delete from model').click();
  dialog = page.getByRole('dialog',{name:'Delete from model'});
  await dialog.getByLabel('Permanently delete from the model').check();
  await button(dialog,'Delete from model').click();

  await tab(page,'History');
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('data-interactive','true');
  for (const [action,values] of [
    ['Created object · Ledger adapter',['Name','Ledger adapter']],
    ['Updated object · Settlement adapter',['Name','Ledger adapter','Settlement adapter']],
    ['Deleted object · Settlement adapter',['Name','Settlement adapter']]
  ]) {
    const trigger = button(page,action);
    await trigger.click();
    dialog = page.getByRole('dialog',{name:action});
    // A has-filter is relative to each row; including the dialog ancestor in its child selector cannot match.
    const row = dialog.getByRole('row').filter({has:page.getByRole('rowheader',{name:'Name',exact:true})});
    await expect(row.locator('th,td')).toHaveText(values);
    if (action.startsWith('Updated')) await page.keyboard.press('Escape');
    else await button(dialog,'Close history details').click();
    await expect(dialog).toHaveCount(0);
    await expect(trigger).toBeFocused();
  }
});
