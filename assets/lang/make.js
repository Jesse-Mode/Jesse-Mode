// builds assets/lang/<code>.txt ("Arabic<tab>translation") from numbered files "n|translation"
//   node assets/lang/make.js <folder with keys.json, dead.json and the numbered files> <code>...
const fs=require('fs');const [dir,...codes]=process.argv.slice(2);
const keys=JSON.parse(fs.readFileSync(dir+'/keys.json','utf8')),dead=new Set(JSON.parse(fs.readFileSync(dir+'/dead.json','utf8')));
const holes=s=>(s.match(/\{\d\}/g)||[]).sort().join(),lines=s=>s.split('\\n').length;
// these two list only what differs from their base language
const over={'zh-HK':'zh-TW','pt-PT':'pt-BR'};
for(const code of codes){
  const got=new Map(),bad=[];
  for(const f of fs.readdirSync(dir).filter(f=>f===code+'.txt'||f.startsWith(code+'.part')).sort())
    for(const l of fs.readFileSync(dir+'/'+f,'utf8').split(/\r?\n/)){if(!l)continue;const m=l.match(/^(\d+)\|(.*)$/);if(!m){bad.push('line? '+l.slice(0,40));continue}got.set(+m[1],m[2])}
  const out=[];
  keys.forEach(([ar,en],i)=>{const t=got.get(i);if(t===undefined){if(!over[code]&&!dead.has(i))bad.push('missing '+i);return}
    if(holes(t)!==holes(en))bad.push(i+' placeholders');if(lines(t)!==lines(en))bad.push(i+' line breaks');if(/(^|[^\\])"/.test(t))bad.push(i+' quote');
    out.push(ar+'\t'+(en.startsWith(' ')&&!t.startsWith(' ')&&!/^(zh|ja)/.test(code)?' ':'')+t+(en.endsWith(' ')&&!t.endsWith(' ')&&!/^(zh|ja)/.test(code)?' ':''))});
  fs.writeFileSync(__dirname+'/'+code+'.txt',out.join('\n')+'\n');
  console.log(code,out.length,'texts',bad.length?'PROBLEMS: '+bad.slice(0,30).join('; '):'ok');
}
