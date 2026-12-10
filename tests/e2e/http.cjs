const {expect}=require('./fixture.cjs');
async function login(a,email='architect@example.test'){
 const form=await a.http('GET','/signin');expect(form.status).toBe(200);
 const token=/name="__RequestVerificationToken"[^>]*value="([^"]+)"/.exec(form.text)[1];
 const cookies=(form.headers['Set-Cookie']||[]).map(x=>x.split(';')[0]).join('; ');
 const r=await a.http('POST','/account/login',new URLSearchParams({email,password:'Test-password-123',__RequestVerificationToken:token}).toString(),{'Content-Type':'application/x-www-form-urlencoded',Cookie:cookies});
 expect(r.status,r.text).toBe(302);expect(r.headers.Location).toEqual(['/']);return {Cookie:r.headers['Set-Cookie'].map(x=>x.split(';')[0]).join('; ')};
}
module.exports={login};
