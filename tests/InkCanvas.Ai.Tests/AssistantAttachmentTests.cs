using System.IO.Compression;
using InkCanvas.Modules.AiAssistant;
using Xunit;

namespace InkCanvas.Ai.Tests;

public sealed class AssistantAttachmentTests
{
    private static async Task<string> Extract(string extension, params (string Name, string Xml)[] parts)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var part in parts)
                {
                    using var stream = new StreamWriter(archive.CreateEntry(part.Name).Open());
                    stream.Write(part.Xml);
                }
            }
            return await AssistantAttachments.ReadTextAsync(path, CancellationToken.None);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task WordKeepsStyledRunsTogetherWithoutDeletedRevisions()
    {
        var text = await Extract(".docx", ("word/document.xml", """
            <w:document xmlns:w="urn:word"><w:body><w:p>
              <w:r><w:t>课堂</w:t></w:r><w:r><w:t>作业</w:t><w:tab/><w:t>Lesson</w:t></w:r>
              <w:del><w:r><w:t>discarded</w:t></w:r></w:del><w:r><w:br/><w:t>2</w:t></w:r>
            </w:p></w:body></w:document>
            """));
        Assert.Contains("课堂作业\tLesson\n2", text.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("discarded", text);
    }

    [Fact]
    public async Task PowerPointUsesPresentationOrderAndOmitsUnreferencedSlides()
    {
        var text = await Extract(".pptx",
            ("ppt/presentation.xml", """
             <presentation xmlns:r="urn:rel"><sldIdLst><sldId id="256" r:id="b"/><sldId id="257" r:id="a"/></sldIdLst></presentation>
             """),
            ("ppt/_rels/presentation.xml.rels", """
             <Relationships>
               <Relationship Id="a" Type="urn:rel/slide" Target="slides/slide10.xml"/>
               <Relationship Id="b" Type="urn:rel/slide" Target="/ppt/slides/slide2.xml"/>
             </Relationships>
             """),
            ("ppt/slides/slide1.xml", "<p><t>orphan</t></p>"),
            ("ppt/slides/slide2.xml", "<p><t>First</t></p>"),
            ("ppt/slides/slide10.xml", "<p><t>Second</t></p>"));
        Assert.DoesNotContain("orphan", text);
        Assert.True(text.Contains("First") && text.IndexOf("First", StringComparison.Ordinal) < text.IndexOf("Second", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SpreadsheetResolvesSharedStringsAtTheCellAndKeepsEmptyColumns()
    {
        var text = await Extract(".xlsx",
            ("xl/workbook.xml", """
             <workbook xmlns:r="urn:rel"><sheets><sheet r:id="s" name="Grades"/></sheets></workbook>
             """),
            ("xl/_rels/workbook.xml.rels", """
             <Relationships><Relationship Id="s" Type="urn:rel/worksheet" Target="worksheets/sheet1.xml"/></Relationships>
             """),
            ("xl/sharedStrings.xml", "<sst><si><t>unused</t></si><si><r><t>小</t></r><r><t>明</t></r></si></sst>"),
            ("xl/worksheets/sheet1.xml", """
             <worksheet><sheetData><row>
               <c r="A1" t="s"><v>1</v></c><c r="C1"><v>92</v></c><c r="D1" t="inlineStr"><is><t>优秀</t></is></c>
             </row></sheetData></worksheet>
             """));
        Assert.Contains("小明\t\t92\t优秀", text);
        Assert.DoesNotContain("unused", text);
    }

    [Fact]
    public async Task OpenDocumentReadsMixedTextAndHeadings()
    {
        var text = await Extract(".odt", ("content.xml", """
            <document xmlns:text="urn:text"><body><text:h>课题</text:h><text:p>首段<text:span>内容</text:span><text:tab/>A</text:p></body></document>
            """));
        Assert.Contains("课题", text);
        Assert.Contains("首段内容\tA", text);
    }
}
