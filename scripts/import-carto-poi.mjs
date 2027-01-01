import fs from 'node:fs/promises';
import path from 'node:path';

const reference = process.argv[2] ?? 'reference/openstreetmap-carto-6.1.0';
const read = async file => (await fs.readFile(path.join(reference,file),'utf8')).replace(/\r\n/g,'\n');
const styles = ['style','landcover','water','amenity-points','stations','buildings','power','golf','water-features'];
const sources = await Promise.all(styles.map(style => read('style/'+style+'.mss')));
const clean = css => css.replace(/\/\*[\s\S]*?\*\/|\/\/[^\r\n]*/g,'');
const variables = Object.fromEntries(sources.flatMap(source =>
    [...clean(source).matchAll(/^\s*(@[\w-]+):\s*([^;]+);/gm)].map(([,key,value]) => [key,value.trim()])));

function color(value) {
    if (value.startsWith('@')) return color(variables[value]);
    if (/^#[a-f\d]{3}$/i.test(value)) return '#'+[...value.slice(1)].map(c => c+c).join('');
    if (/^#[a-f\d]{6}$/i.test(value)) return value;
    const [,input,percent] = value.match(/^darken\((@[\w-]+),\s*(\d+)%\)$/) ?? [];
    if (!input) throw new Error('Unsupported color '+value);
    const rgb = color(input).slice(1).match(/../g).map(x => parseInt(x,16)/255);
    const lo = Math.min(...rgb), hi = Math.max(...rgb);
    const oldLight = (lo+hi)/2;
    const light = Math.max(0,oldLight-Number(percent)/100);
    const oldChroma = hi-lo;
    const chroma = oldChroma === 0 ? 0 :
        oldChroma * (1-Math.abs(2*light-1))/(1-Math.abs(2*oldLight-1));
    return '#'+rgb.map(c => Math.round(255*(light+(oldChroma === 0 ? 0 : (c-oldLight)*chroma/oldChroma)))
        .toString(16).padStart(2,'0')).join('');
}

const layers = new Set(['amenity-points','amenity-low-priority','railway-crossings',
    'stations','entrances','power-towers','amenity-line', 'water-barriers-point']);
const assets = new Map();
const rules = [];
const project = await read('project.mml');
const minZooms = new Map([...project.matchAll(/^  - id: ([\w-]+)\n([\s\S]*?)(?=^  - id: |$(?![\s\S]))/gm)]
    .map(([,layer,block]) => [layer,block.match(/^\s+minzoom:\s*(\d+)/m)?.[1]]));

function block(tokens, index, parents, top = false) {
    while (index < tokens.length) {
        const token = tokens[index++].trim();
        if (token === '}') return index;
        if (token.endsWith('{')) {
            const selectors = token.slice(0,-1).trim().split(/\s*,\s*(?![^\[]*\])/).filter(Boolean);
            const children = [];
            for (const selector of selectors) {
                const [,layer] = selector.match(/^#([\w-]+)/) ?? [];
                const [,attachment] = selector.match(/::([\w-]+)/) ?? [];
                if (top && !layers.has(layer)) continue;
                const filters = [...selector.matchAll(/\[([^\]]+)\]/g)].map(([,condition]) => condition.trim());
                for (const parent of parents) children.push({
                    layer: layer ?? parent.layer, attachment: attachment ?? parent.attachment,
                    filters: [...parent.filters,...filters]
                });
            }
            index = block(tokens,index,children);
            continue;
        }
        const [,instance = '', property,value] =
            token.match(/^(?:(\w+)\/)?marker-(file|fill|width|height|opacity|line-color|line-width|allow-overlap|ignore-placement|transform):\s*(.+);$/s) ?? [];
        if (!property || !parents.length || top) continue;
        for (const {layer,attachment,filters} of parents) {
            if (!layers.has(layer)) continue;
            let setting = value.trim();
            if (property === 'file') {
                const [,file] = setting.match(/^url\('([^']+)'\)$/) ?? [];
                if (!file) throw new Error('Unsupported marker file '+setting);
                setting = path.basename(file,'.svg');
                if (assets.has(setting) && assets.get(setting) !== file) throw new Error('Duplicate symbol '+setting);
                assets.set(setting,file);
            }
            if (property === 'fill' || property === 'line-color') setting = color(setting);
            if (setting.startsWith('@')) setting = variables[setting];
            rules.push({layer,attachment:attachment ?? '',instance,filters,property,value:setting});
        }
    }
}

for (const source of sources) {
    const tokens = clean(source).match(/[^{};]+[;{]|}/g) ?? [];
    block(tokens,0,[{filters:[]}],true);
}

// Apply less specific selectors first. Equal specificity follows source order.
rules.sort((a,b) => a.filters.length-b.filters.length);
const entries = new Map();
for (const [order,rule] of rules.entries()) {
    const parsed = rule.filters.map(filter => {
        const m = filter.match(/^"?([\w:-]+)"?\s*(!=|>=|<=|=|>|<)\s*(?:'([^']*)'|(null|-?[\d.]+))$/);
        if (!m) throw new Error('Unsupported selector '+filter);
        const [,key,op,string,literal] = m;
        return [key,op,string ?? literal];
    });
    const feature = parsed.find(([key,op]) => key === 'feature' && op === '=')?.[2];
    const index = feature ? rule.layer+':'+feature : rule.layer;
    const minZoom = minZooms.get(rule.layer);
    if (minZoom) parsed.push(['zoom','>=',minZoom]);
    const row = [String(order),rule.attachment,rule.instance,rule.property,rule.value,
        ...parsed.flat().map(x => String(x))];
    if (!entries.has(index)) entries.set(index,[]);
    entries.get(index).push(row);
}
const data = [...entries].sort(([a],[b]) => a.localeCompare(b)).map(([key,rows]) =>
    '  '+JSON.stringify(key)+': [\n'+rows.map(row => '    '+JSON.stringify(row)).join(',\n')+'\n  ]');
const common = await read('common-values.sql');
for (const key of ['shop','office']) {
    const values = [...common.matchAll(/\('([^']+)', '((?:[^']|'')+)'\)/g)]
        .filter(match => match[1] === key).map(match => match[2].replaceAll("''","'"));
    data.unshift('  '+JSON.stringify('$'+key)+': '+JSON.stringify([values]));
}
await fs.writeFile('assets/styles/poi.json','{\n'+data.join(',\n')+'\n}\n');
await Promise.all([...assets].map(([name,source]) =>
    fs.copyFile(path.join(reference,source),'assets/poi/'+name+'.svg')));
console.log(rules.length+' declarations, '+assets.size+' SVG symbols');
