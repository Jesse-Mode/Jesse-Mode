// lists every Arabic key of src/Lang.cs with its English text; used to make and check assets/lang/*.txt
const fs=require('fs');const s=fs.readFileSync(__dirname+'/../../src/Lang.cs','utf8');
const body=s.slice(s.indexOf('Pairs = {'));
const all=[];for(const m of body.matchAll(/\/\/[^\r\n]*|"((?:[^"\\]|\\.)*)"/g))if(m[1]!==undefined)all.push(m[1]);
const seen=new Map();for(let i=0;i+1<all.length;i+=2)seen.set(all[i],all[i+1]);
module.exports=[...seen];
if(require.main===module){const p=module.exports;console.log('keys',p.length,'english chars',p.reduce((n,x)=>n+x[1].length,0),'with {n}',p.filter(x=>/\{\d\}/.test(x[1])).length,'with \\n',p.filter(x=>x[1].includes('\\n')).length)}
