# 0.16.0 출시 결과 (2026-12-17)

## 범위
- 쪽 삽입에서 그림(PNG·JPEG·BMP·GIF·WebP) 선택, 썸네일 패널·창에 끌어놓기 → A4에 맞춘 한 쪽.
- 파일 → 다른 형식으로 저장 → "이미지로 내보내기…"(쪽 범위·PNG/JPEG·DPI·JPEG 화질·폴더, 직전 폴더 기억).
- 주석 글상자·타자기 편집 칸 "Ω" 특수문자 단추.
- 한글 입력기 한자/특수문자 후보 선택 시 원래 조합 글자가 들어가던 버그 수정(`ImeCommitOrderFix`). `ImeDiag`는 `#if IMEDIAG` 전용.

## 검증
- 병합(ecca563) 뒤 `dotnet test PdfEditor.sln`: 알려진 `V16ObjectMapSpike` 1건(Expected 232 / Actual 231, 비공개 PDF 의존)만 실패. 나머지 통과(App.Tests 1040, Document 465, Appearance 303, Optimize 73, Exchange 73, Pdf.Native 106, TextEdit 284/285).
- 사용자 손 시험 통과(관제 세션 보고).

## 패키지 (`artifacts/`)
| 파일 | 크기(byte) | SHA-256 |
|---|---|---|
| SedolPDF-0.16.0-setup-win-x64.exe | 47474918 | 01edae32b0a6469b2b32e0a0fcafb55d979d98fdcda2908aa2dc69b8f51059ed |
| SedolPDF-0.16.0-portable-win-x64.zip | 64349278 | 85d4f875c287c027145cf4cc66048d6797b71c94f021404237e5583c2dc47616 |
| SedolPDF-0.16.0-win-x64.msix | 64221719 | 44e67937e66bb394f81133ffbcd61b655ca17ff96d260fd4f66527813042eee9 |

## 배포
- 커밋: ecca563(병합) → a69c2eb(버전·README·스토어 문구). 태그 v0.16.0은 a69c2eb, origin 푸시 완료.
- GitHub 릴리스: https://github.com/jaeminiz/SedolPDF/releases/tag/v0.16.0 (설치 exe, 포터블 zip, SHA256SUMS-0.16.0.txt).
- 스토어: 제출 15(MSIX 0.16.0.0, 0.15.0 패키지는 자동 제거)를 인증에 제출함(상태 "인증에서 업데이트", 2026-12-17). 영어·한국어 "새로운 기능"에 0.16.0 추가. 업로드는 임시 로컬 서버 방식(끝난 뒤 서버 종료).
