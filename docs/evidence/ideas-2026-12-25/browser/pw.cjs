const { chromium } = require('../../../../tests/e2e/node_modules/playwright')
const fs=require('fs'),path=require('path'),os=require('os')
module.exports = async () => { try { return await chromium.launch() } catch { const d=path.join(os.homedir(),'.cache/ms-playwright'); const c=fs.readdirSync(d).filter(x=>x.startsWith('chromium_headless_shell')).pop(); const f=require('child_process').execSync(`find ${d}/${c} -type f -name '*headless*shell' | head -1`).toString().trim(); return chromium.launch({executablePath:f}) } }
