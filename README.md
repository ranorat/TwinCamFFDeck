# TwinCamFFDeck
左右2系統の DirectShow デバイス（L / R）を対象とした、.NET 10 / WPF ベースの  
立体視（ステレオ）プレビュー・録画・静止画取得コントローラーです。  

外部の `ffmpeg.exe` / `ffplay.exe` を利用する構成のため  
本リポジトリおよび配布バイナリに FFmpeg バイナリは同梱しません。  

## 主な機能

・**左右（L / R）同時プレビュー・録画**:  
　パイプ構成のプレビューおよび MPEG-TS 録画＋UDP 配信を管理します。  
・**プレビューウィンドウの自動整列による並べて表示**:  
　プレビューウインドウの回転（0° / 90° / 180° / 270°）に応じたサイズ追従に対応します。  
　録画時に回転は適用されませんので、録画のファイルを編集してください。  
 　(例．ffmpeg -i input.ts -c copy -metadata:s:v:0 rotate=90 output.mp4 )  
・**オーバーレイ表示**:  
　中間点（十字＋赤点）や 5x5 罫線の描画、プレビュー音量調整に対応します。  
・**静止画取得（PNG）**:  
　プレビュー中・録画中（UDP プレビュー一時停止／再開）を問わず PNG スナップショットを保存します。  
　(プレビューウインドウが一時的に閉じる処理になっています。)  
・**詳細設定ダイアログ**:  
　`ffplay` 起動画面サイズ（既定 `768x432`）、入力バッファ `-rtbufsize`（既定 `512M`）  
　UDP 基準ポート（既定 `55001`、L音声 `+1` / R映像 `+2` / R音声 `+3`）を設定できます。  
・**設定ファイル保存**:  
　ソフト終了後に設定値をsettings.jsonに保存します。

## 動作環境・前提

・**OS**: Windows（.NET 10 WPF デスクトップアプリ）
* **外部バイナリ**: `ffmpeg.exe` および `ffplay.exe`最新版推奨。  
  例: [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) の Windows ビルド）  
  開発時に利用のバージョン  
  「ffmpeg version 2026-12-14-git-60a52807d7-essentials_build-www.gyan.dev Copyright (c) 2000-2026 the FFmpeg developers  
　　built with gcc 16.2.0 (Rev7, Built by MSYS2 project)」  
* `ffmpeg.exe` のパスを指定すると、同一フォルダ内の `ffplay.exe` が自動検出されます。  
・実行に　.NET 10.0 デスクトップランタイムが必要になります。  
　[.NET 10.0 Desktop Runtime](https://dotnet.microsoft.com/ja-jp/download/dotnet/thank-you/runtime-desktop-10.0.16-windows-x64-installer)

## ビルドと実行

dotnet restore  
dotnet build -c Release  

・ランタイムのインストールが不要  
　dotnet publish -c Release -r win-x64 --self-contained false  
・ランタイムのインストールが必要  
　dotnet publish -c Release -r win-x64 --self-contained true


# 使い方（概要）

1. 「基本・パス設定（共通）」で ffmpeg.exe のパスと保存先フォルダを指定します  
　　未指定時はユーザーのビデオフォルダを参照します）。
2. 「デバイス再取得」で左右の映像／音声デバイスとフォーマットを選択します。
3. 必要に応じて「エンコード設定」や「設定...」から ffplay サイズ・-rtbufsize・UDP ポートを調整します。
4. 「▶ プレビュー」「● 録画開始」「■ 停止」「📺 UDP再表示」「📷 静止画 (PNG)」で操作します。
