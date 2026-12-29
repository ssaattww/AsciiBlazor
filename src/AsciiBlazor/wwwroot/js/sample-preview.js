import { convert } from '../vendor/asciidoctor-4.4.0/index.js';

const sample = `= AsciiBlazor 表示確認
:status: 確認済み

== 閲覧テスト

状態: *{status}*

* 一件目
* 二件目

[cols="1,1",options="header"]
|===
|項目 |値
|件数 |2
|===

[source,csharp]
----
var message = "<tag>";
----`;

// 本体に同梱した固定のサンプルのみを変換する。
export function convertSample() {
    return convert(sample, { safe: 'secure', standalone: false, attributes: { showtitle: '' } });
}
