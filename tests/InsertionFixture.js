// Expected insertion values for standalone browser fixtures. The deployed app
// obtains these from InsertionCatalog; the real app tests exercise that path.
import {mountVisual as mount} from '../src/AsciiBlazor/wwwroot/js/visual-document.js';
const ordinary=[
    {key:'table',label:'表'}, {key:'image',label:'画像',raw:'image::image.png[画像の説明]'},
    {key:'heading',label:'見出し',raw:'== 見出し'}, {key:'ulist',label:'箇条書き',raw:'* 項目'},
    {key:'olist',label:'番号付きリスト',raw:'. 項目'}, {key:'code',label:'コードブロック',raw:'[source]\n----\nコード\n----'},
    {key:'quote',label:'引用',raw:'____\n引用文\n____'}
];
export function mountVisual(frame,html,dotnet,generation,figures=false){
    return mount(frame,html,dotnet,generation,figures?[...ordinary,{key:'drawing',label:'図',menuLabel:'図を作成'}]:ordinary);
}
