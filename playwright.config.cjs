const {defineConfig}=require('playwright/test');
const browserOnly=process.argv.some(a=>a.includes('chromium'));
const contractOnly=process.argv.some(a=>a.includes('contract'));
module.exports=defineConfig({
  testDir:'tests/e2e',timeout:45000,expect:{timeout:8000},fullyParallel:true,workers:process.env.CI?2:3,
  reporter:[['list'],['json',{outputFile:'test-results/results.json'}]],
  projects:[{name:'contract',testMatch:'**/*.contract.spec.cjs'},{name:'chromium',testMatch:'**/*.browser.spec.cjs',use:{
    browserName:'chromium',baseURL:'http://127.0.0.1:5197',trace:'retain-on-failure',
    launchOptions:process.env.CHROME_BIN?{executablePath:process.env.CHROME_BIN}:{}
  }}],
  webServer:contractOnly&&!browserOnly?undefined:{command:'node tests/start-test-server.cjs',url:'http://127.0.0.1:5197/health',reuseExistingServer:false,timeout:90000}
});

