#if DEBUG
using System.IO.Compression;
using System.Text;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Seeding;

/// <summary>What <see cref="WorkspaceSeed.Populate"/> created, for callers that open or assert on it.</summary>
/// <remarks>
/// <see cref="ScienceNotes"/> is the synthetic broad project: one mixed File,
/// <see cref="ClassNotes"/>, for Slice B's move captures to split. <see cref="SliceD"/> is null
/// when the seed stopped at Slice C's set.
/// </remarks>
internal sealed record SeededWorkspace(
    Project PhysicsBridge,
    ProjectFile Reference,
    ProjectFile Photos,
    ProjectFile LabDrive,
    Project Overgrome,
    Project StockBot,
    Area School,
    Area Personal,
    Project EconReview,
    Project ScienceNotes,
    ProjectFile ClassNotes,
    ProjectSection Materials,
    ProjectSection Areas,
    ProjectSection Mobs,
    SeededSliceD? SliceD);

/// <summary>
/// Slice D's additions: Physics Bridge's Sequence and Log, Overgrome's Writing section and its
/// "Concept art" File (two of whose cards are attached to a Mobs item), Stock Bot's Tracker and Log.
/// </summary>
internal sealed record SeededSliceD(
    ProjectSection BuildProcedure,
    ProjectSection LoadTests,
    ProjectSection Story,
    ProjectFile ConceptArt,
    ProjectSection Indicators,
    ProjectSection Backtests);

/// <summary>
/// The sample set <c>bb seed</c> writes and gate captures show. It goes through the
/// Application services only (<see cref="ProjectService"/>, <see cref="SectionService"/> and
/// <see cref="CalendarService"/>), never SQL: stored documents and images are small
/// generated files imported the way a user's pick is, so storage and the reconciler own
/// their paths, and session outcomes are recorded the way the Calendar records them. The set
/// grows with each slice.
/// </summary>
internal static class WorkspaceSeed
{
    /// <summary>The Drive folder id the "Lab Drive" File names. No sync ever runs against it.</summary>
    public const string LabDriveFolderId = "bb-seed-lab-drive";

    /// <summary>
    /// How far ahead of the seed clock's today Physics Bridge's target date sits, so a fresh
    /// <c>bb seed</c> always shows an upcoming date. Captures stay stable because their clock is fixed.
    /// </summary>
    public const int PhysicsBridgeTargetDays = 11;

    /// <summary>
    /// Writes the sample set. <paramref name="throughSliceC"/> stops at the set as it stood after
    /// Slice C, for tests written against that fixture before Slice D added sections to the same
    /// projects; <c>bb seed</c> and the gate captures always write the whole set.
    /// </summary>
    public static SeededWorkspace Populate(
        ProjectService projects, SectionService sections, CalendarService calendar, bool throughSliceC = false)
    {
        var source = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"beboosted-seed-source-{Guid.NewGuid():N}")).FullName;
        try
        {
            var bridge = projects.CreateProject("Physics Bridge");
            var reference = projects.CreateFile(bridge.Id, "Reference", "Specs, rubric and templates.");
            var photos = projects.CreateFile(bridge.Id, "Photos", "Build and test photos.");
            var labDrive = projects.CreateLinkedFile(bridge.Id, "Lab Drive", LabDriveFolderId);

            var trussDesign = projects.ImportFile(
                photos.Id, ResourceKind.Image,
                Write(source, "final_truss_design.png", SamplePng.Truss()), "Final truss design");
            projects.ImportFile(
                photos.Id, ResourceKind.Image,
                Write(source, "joint_test.png", SamplePng.Joint()), "Joint test");

            var specSheet = projects.ImportFile(
                reference.Id, ResourceKind.Document,
                Write(source, "spec_sheet_v2.pdf", SamplePdf.WithLine("Physics Bridge: spec sheet v2")), "Spec sheet v2");
            projects.ImportFile(
                reference.Id, ResourceKind.Document,
                Write(source, "rubric_physics2.pdf", SamplePdf.WithLine("Physics Bridge: grading rubric")), "Grading rubric");
            projects.ImportFile(
                reference.Id, ResourceKind.Document,
                Write(source, "gusset_template.pdf", SamplePdf.WithLine("Gusset template, 1:1")), "Gusset template");
            projects.ImportFile(
                reference.Id, ResourceKind.Document,
                Write(source, "lab_report_outline.docx", SampleDocx.WithParagraph("Lab report outline")), "Lab report outline");

            projects.AddLink(reference.Id, "Balsa supplier", "https://woodshop.example");
            projects.AddLink(reference.Id, "Truss calculator", "https://calc.example/truss");
            projects.AddNote(
                reference.Id, "Glue cure times",
                "PVA: clamp 30 min, full cure 24 h.\nCA: sets in 10 s, brittle.");

            // Pin order matters: the Board lists pinned cards in the order they were pinned.
            projects.PinResource(trussDesign.Id);
            projects.PinResource(specSheet.Id);

            var overgrome = projects.CreateProject("Overgrome");
            var stockBot = projects.CreateProject("Stock Bot");
            var econ = projects.CreateProject("Econ Unit 4 Review");

            // Slice B: areas in the index's order, School first; each project's area and status.
            var school = projects.CreateArea("School");
            var personal = projects.CreateArea("Personal");
            projects.MoveProjectToArea(bridge.Id, school.Id);
            // The project was made at the seed clock's now, so its creation date is that clock's today.
            projects.SetProjectTargetDate(
                bridge.Id, DateOnly.FromDateTime(bridge.CreatedAt.Date).AddDays(PhysicsBridgeTargetDays));
            projects.MoveProjectToArea(econ.Id, school.Id);
            projects.SetProjectStatus(econ.Id, ProjectStatus.Done);
            projects.MoveProjectToArea(overgrome.Id, personal.Id);
            projects.MoveProjectToArea(stockBot.Id, personal.Id);
            projects.SetProjectStatus(stockBot.Id, ProjectStatus.Paused);

            var (scienceNotes, classNotes) = PopulateBroadProject(projects, source);

            // Slice C: Trackers and their items, then tasks with sessions resolved over the
            // two weeks before the seed clock's today.
            var today = DateOnly.FromDateTime(bridge.CreatedAt.Date);
            var (materials, areas, mobs) = PopulateTrackers(sections, bridge, overgrome);
            var labReport = PopulateTasks(sections, calendar, today, bridge, overgrome, stockBot, materials, mobs);

            // Slice D: Sequence, Log and Writing sections, and cards attached to items.
            SeededSliceD? sliceD = null;
            if (!throughSliceC)
            {
                var (procedure, loadTests) = PopulatePhysicsBridgeSections(
                    projects, sections, calendar, today, bridge, reference, labReport);
                var (story, conceptArt) = PopulateOvergromeSections(projects, sections, source, overgrome, mobs);
                var (indicators, backtests) = PopulateStockBotSections(sections, today, stockBot);
                sliceD = new SeededSliceD(procedure, loadTests, story, conceptArt, indicators, backtests);
            }

            return new SeededWorkspace(
                bridge, reference, photos, labDrive, overgrome, stockBot,
                school, personal, econ, scienceNotes, classNotes, materials, areas, mobs, sliceD);
        }
        finally
        {
            try
            {
                Directory.Delete(source, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The imports copied the bytes; a leftover temp source folder is harmless.
            }
        }
    }

    /// <summary>Physics Bridge's "Materials" (Qty), and Overgrome's "Areas" and "Mobs" (HP), with their items.</summary>
    private static (ProjectSection Materials, ProjectSection Areas, ProjectSection Mobs) PopulateTrackers(
        SectionService sections, Project bridge, Project overgrome)
    {
        var materials = sections.CreateSection(bridge.Id, SectionKind.Tracker, "Materials", "Qty");
        AddItem(sections, materials, "Balsa strips", ItemStatus.InProgress, 24, "1/8 in square, 36 in long.");
        AddItem(sections, materials, "Wood glue", ItemStatus.Done, 1, "PVA, the yellow kind.");
        AddItem(sections, materials, "Gusset plates", ItemStatus.InProgress, 16, null);
        AddItem(sections, materials, "Pins", ItemStatus.Planned, 40, null);

        var areas = sections.CreateSection(overgrome.Id, SectionKind.Tracker, "Areas", null);
        AddItem(sections, areas, "Fungal Caves", ItemStatus.InProgress, null, "The opening area. Low light, glowing caps.");
        AddItem(sections, areas, "Spore Fields", ItemStatus.Planned, null, null);
        AddItem(sections, areas, "Hollow Stump", ItemStatus.Planned, null, null);

        var mobs = sections.CreateSection(overgrome.Id, SectionKind.Tracker, "Mobs", "HP");
        AddItem(sections, mobs, "Spore Crawler", ItemStatus.InProgress, 40, "Slow; bursts into spores when hit.");
        AddItem(sections, mobs, "Mycelium Knight", ItemStatus.Planned, 220, null);
        AddItem(sections, mobs, "Puffcap", ItemStatus.Done, 12, null);
        return (materials, areas, mobs);
    }

    private static void AddItem(
        SectionService sections, ProjectSection section, string title, ItemStatus status, double? number, string? spec)
    {
        var item = sections.CreateItem(section.Id, title);
        if (status != ItemStatus.Planned)
        {
            sections.SetItemStatus(item.Id, status);
        }

        if (number is not null)
        {
            sections.SetItemNumber(item.Id, number);
        }

        if (spec is not null)
        {
            sections.SetItemSpec(item.Id, spec);
        }
    }

    /// <summary>
    /// Six tasks, three linked to items, each with one-off sessions over the two weeks before
    /// <paramref name="today"/>, resolved through the Calendar's own outcome path. One session of
    /// "Cut balsa strips" didn't happen, so its item's evidence (3 sessions) leaves one out.
    /// Returns "Write the lab report intro", which Slice D links to a Build procedure step.
    /// </summary>
    private static TaskItem PopulateTasks(
        SectionService sections, CalendarService calendar, DateOnly today, Project bridge, Project overgrome,
        Project stockBot, ProjectSection materials, ProjectSection mobs)
    {
        var materialItems = sections.GetItems(materials.Id);
        var mobItems = sections.GetItems(mobs.Id);

        AddTask(
            calendar, today, bridge, "Cut balsa strips", Item(materialItems, "Balsa strips"), new TimeOnly(15, 0),
            (12, 60, BlockOutcome.Done), (8, 90, BlockOutcome.Done), (5, 30, BlockOutcome.DidntHappen),
            (3, 45, BlockOutcome.Done));
        AddTask(
            calendar, today, bridge, "Glue the gussets", Item(materialItems, "Gusset plates"), new TimeOnly(17, 0),
            (6, 60, BlockOutcome.Done), (1, 30, BlockOutcome.Done));
        var labReport = AddTask(
            calendar, today, bridge, "Write the lab report intro", null, new TimeOnly(10, 0),
            (4, 45, BlockOutcome.Done));
        AddTask(
            calendar, today, overgrome, "Sketch the Spore Crawler", Item(mobItems, "Spore Crawler"), new TimeOnly(19, 0),
            (10, 60, BlockOutcome.Done), (2, 90, BlockOutcome.Done));
        AddTask(
            calendar, today, overgrome, "Draft the opening cutscene", null, new TimeOnly(13, 0),
            (7, 120, BlockOutcome.Done));
        AddTask(
            calendar, today, stockBot, "Backtest the RSI rule", null, new TimeOnly(20, 0),
            (9, 60, BlockOutcome.Done));
        return labReport;
    }

    private static SectionItemId Item(IReadOnlyList<SectionItem> items, string title)
        => items.First(item => item.Title == title).Id;

    /// <summary>The task and its item are written together, as the task editor's save writes them.</summary>
    private static TaskItem AddTask(
        CalendarService calendar, DateOnly today, Project project, string title,
        SectionItemId? itemId, TimeOnly start, params (int DaysAgo, int Minutes, BlockOutcome Outcome)[] sessions)
    {
        var task = calendar.CreateTask(new TaskDetailsRequest(title, project.Id, null, null, itemId));
        foreach (var (daysAgo, minutes, outcome) in sessions)
        {
            var session = calendar.AddSession(
                task.Id, new TaskScheduleRequest(today.AddDays(-daysAgo), start, start.AddMinutes(minutes), null));
            calendar.RecordOutcome(session.Id, outcome);
        }

        return task;
    }

    /// <summary>
    /// Physics Bridge's Sequence "Build procedure" (8 steps, the first 3 checked; step 03 carries
    /// the Gusset template card; step 08 has spec text and the open lab-report task, which gains
    /// an upcoming session) and its Log "Load tests" (Failure load in kg, higher is better).
    /// </summary>
    private static (ProjectSection Procedure, ProjectSection LoadTests) PopulatePhysicsBridgeSections(
        ProjectService projects, SectionService sections, CalendarService calendar, DateOnly today, Project bridge,
        ProjectFile reference, TaskItem labReport)
    {
        var procedure = sections.CreateSection(bridge.Id, SectionKind.Sequence, "Build procedure", null);
        string[] titles =
        [
            "Cut balsa strips to length", "Glue the bottom chords", "Cut gussets from the template",
            "Glue the gussets", "Assemble the side trusses", "Join trusses with cross members", "Cure 24 h",
            "Write up the lab report",
        ];
        var steps = titles.Select(title => sections.CreateItem(procedure.Id, title)).ToList();
        foreach (var done in steps.Take(3))
        {
            sections.SetItemStatus(done.Id, ItemStatus.Done);
        }

        var template = projects.GetResources(reference.Id).First(r => r.Title == "Gusset template");
        sections.AttachCard(steps[2].Id, template.Id);

        sections.SetItemSpec(steps[7].Id, "Intro, method, a results table, then one paragraph on how it failed.");
        sections.LinkTaskToItem(labReport.Id, steps[7].Id);
        calendar.AddSession(
            labReport.Id, new TaskScheduleRequest(today.AddDays(2), new TimeOnly(15, 0), new TimeOnly(16, 30), null));

        var loadTests = sections.CreateSection(
            bridge.Id, SectionKind.Log, "Load tests", "Failure load", "kg", higherIsBetter: true);
        sections.AddLogEntry(loadTests.Id, today.AddDays(-21), "Test 1 · prototype", 12, null);
        sections.AddLogEntry(loadTests.Id, today.AddDays(-14), "Test 2 · single truss", 19, null);
        sections.AddLogEntry(loadTests.Id, today.AddDays(-7), "Test 3 · full bridge v1", 31, null);
        sections.AddLogEntry(
            loadTests.Id, today.AddDays(-3), "Test 4 · full bridge v2", 28,
            "Snapped at the left gusset. The glue joint failed, not the wood.");
        return (procedure, loadTests);
    }

    /// <summary>Placeholder prose for Overgrome's "Story": fictional, and plainly a stand-in.</summary>
    private const string StoryProse =
        "Placeholder story text. The caves glow a faint green where the caps grow thickest, and "
        + "nothing down here has a name yet.\n\n"
        + "A sample paragraph: the Puffcaps drift between the stalks, and the Spore Crawler follows "
        + "the light at the speed of a slow afternoon.\n\n"
        + "Another stand-in paragraph, to be replaced by the real draft. The Mycelium Knight waits at "
        + "the far end of the Hollow Stump, and no one has asked it why.";

    /// <summary>
    /// Overgrome's Writing "Story", made through the Writing-section path so its Note lands in an
    /// ordinary File ("Notes", made for it); then a "Concept art" File of image cards, two of them
    /// attached to the Mycelium Knight.
    /// </summary>
    private static (ProjectSection Story, ProjectFile ConceptArt) PopulateOvergromeSections(
        ProjectService projects, SectionService sections, string source, Project overgrome, ProjectSection mobs)
    {
        var story = projects.CreateWritingSection(overgrome.Id, "Story");
        projects.UpdateNote(
            story.NoteResourceId ?? throw new InvalidOperationException("The Writing section has no Note."),
            StoryProse);

        var conceptArt = projects.CreateFile(overgrome.Id, "Concept art", "Sketches for mobs and areas.");
        projects.ImportFile(
            conceptArt.Id, ResourceKind.Image,
            Write(source, "spore_crawler_sketch.png", SamplePng.Crawler()), "Spore Crawler sketch");
        var knight = projects.ImportFile(
            conceptArt.Id, ResourceKind.Image,
            Write(source, "knight_silhouette.png", SamplePng.Knight()), "Knight silhouette");
        var armor = projects.ImportFile(
            conceptArt.Id, ResourceKind.Image,
            Write(source, "knight_armor_study.png", SamplePng.Armor()), "Knight armor study");

        var mycelium = sections.GetItems(mobs.Id).First(item => item.Title == "Mycelium Knight");
        sections.AttachCard(mycelium.Id, knight.Id);
        sections.AttachCard(mycelium.Id, armor.Id);
        return (story, conceptArt);
    }

    /// <summary>Stock Bot's Tracker "Indicators" and Log "Backtests" (Sharpe, no unit).</summary>
    private static (ProjectSection Indicators, ProjectSection Backtests) PopulateStockBotSections(
        SectionService sections, DateOnly today, Project stockBot)
    {
        var indicators = sections.CreateSection(stockBot.Id, SectionKind.Tracker, "Indicators", null);
        AddItem(sections, indicators, "RSI", ItemStatus.InProgress, null, "14-day window; buy under 30, sell over 70.");
        AddItem(sections, indicators, "Moving average crossover", ItemStatus.Planned, null, null);

        var backtests = sections.CreateSection(stockBot.Id, SectionKind.Log, "Backtests", "Sharpe", null);
        sections.AddLogEntry(backtests.Id, today.AddDays(-30), "RSI only, 2 years", 0.6, null);
        sections.AddLogEntry(backtests.Id, today.AddDays(-16), "RSI with a stop loss", 0.9, "Fewer trades, smaller drawdowns.");
        sections.AddLogEntry(backtests.Id, today.AddDays(-9), "RSI and crossover", 0.8, null);
        return (indicators, backtests);
    }

    /// <summary>
    /// A fictional broad project with no area: one File mixing two subjects' material, in a
    /// group per subject plus loose cards, so a move can split it.
    /// </summary>
    private static (Project Project, ProjectFile File) PopulateBroadProject(ProjectService projects, string source)
    {
        var project = projects.CreateProject("Science Notes");
        var file = projects.CreateFile(project.Id, "Class Notes", "Chemistry and biology, mixed.");
        var chemistry = projects.CreateGroup(file.Id, "Chemistry");
        var biology = projects.CreateGroup(file.Id, "Biology");

        var titration = projects.ImportFile(
            file.Id, ResourceKind.Document,
            Write(source, "titration_lab.pdf", SamplePdf.WithLine("Titration lab")), "Titration lab");
        var molarMass = projects.AddNote(
            file.Id, "Molar mass reminders", "Sum the atomic masses.\nKeep units in g/mol.");
        var cells = projects.ImportFile(
            file.Id, ResourceKind.Document,
            Write(source, "cell_structure.docx", SampleDocx.WithParagraph("Cell structure")), "Cell structure");
        var folding = projects.AddLink(file.Id, "Protein folding", "https://biology.example/folding");
        projects.ImportFile(
            file.Id, ResourceKind.Document,
            Write(source, "course_syllabus.pdf", SamplePdf.WithLine("Course syllabus")), "Course syllabus");
        projects.AddLink(file.Id, "Periodic table", "https://chemistry.example/periodic-table");

        projects.MoveResourceToGroup(titration.Id, chemistry.Id);
        projects.MoveResourceToGroup(molarMass.Id, chemistry.Id);
        projects.MoveResourceToGroup(cells.Id, biology.Id);
        projects.MoveResourceToGroup(folding.Id, biology.Id);
        return (project, file);
    }

    private static string Write(string folder, string fileName, byte[] bytes)
    {
        var path = Path.Combine(folder, fileName);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Small valid RGB PNGs: graph paper with a drawing in graphite.</summary>
    private static class SamplePng
    {
        private const int Width = 160;
        private const int Height = 120;

        /// <summary>A Warren truss: a bottom chord, a shorter top chord, and alternating diagonals.</summary>
        public static byte[] Truss() => Encode(
            1.0,
            (20, 85, 140, 85), (40, 40, 120, 40),
            (20, 85, 40, 40), (40, 40, 60, 85), (60, 85, 80, 40), (80, 40, 100, 85),
            (100, 85, 120, 40), (120, 40, 140, 85));

        /// <summary>Two balsa strips glued across each other.</summary>
        public static byte[] Joint() => Encode(3.5, (20, 60, 140, 60), (80, 15, 80, 105));

        /// <summary>A low mushroom cap on six short legs.</summary>
        public static byte[] Crawler() => Encode(
            1.5,
            (30, 70, 50, 45), (50, 45, 80, 38), (80, 38, 110, 45), (110, 45, 130, 70), (30, 70, 130, 70),
            (45, 70, 38, 92), (65, 70, 62, 95), (85, 70, 88, 95), (105, 70, 112, 92));

        /// <summary>A tall figure: a pointed helm, a long body and a staff beside it.</summary>
        public static byte[] Knight() => Encode(
            1.5,
            (80, 12, 68, 30), (80, 12, 92, 30), (68, 30, 92, 30), (68, 30, 62, 100), (92, 30, 98, 100),
            (62, 100, 98, 100), (115, 15, 115, 108));

        /// <summary>A breastplate study: a shield shape split down the middle.</summary>
        public static byte[] Armor() => Encode(
            1.5,
            (50, 25, 110, 25), (50, 25, 55, 75), (110, 25, 105, 75), (55, 75, 80, 100), (105, 75, 80, 100),
            (80, 25, 80, 100));

        private static byte[] Encode(double halfWidth, params (int X1, int Y1, int X2, int Y2)[] strokes)
            => Encode((x, y) => strokes.Any(s => DistanceToSegment(x, y, s) <= halfWidth));

        private static double DistanceToSegment(int x, int y, (int X1, int Y1, int X2, int Y2) s)
        {
            double dx = s.X2 - s.X1, dy = s.Y2 - s.Y1;
            var t = Math.Clamp((((x - s.X1) * dx) + ((y - s.Y1) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
            var px = s.X1 + (t * dx) - x;
            var py = s.Y1 + (t * dy) - y;
            return Math.Sqrt((px * px) + (py * py));
        }

        private static byte[] Encode(Func<int, int, bool> ink)
        {
            var raw = new byte[Height * ((Width * 3) + 1)];
            var i = 0;
            for (var y = 0; y < Height; y++)
            {
                raw[i++] = 0; // filter: none
                for (var x = 0; x < Width; x++)
                {
                    var (r, g, b) = ink(x, y)
                        ? ((byte)0x3A, (byte)0x3A, (byte)0x3A)
                        : (x % 10 == 0 || y % 10 == 0)
                            ? ((byte)0xD8, (byte)0xE2, (byte)0xEA)
                            : ((byte)0xFB, (byte)0xF9, (byte)0xF4);
                    raw[i++] = r;
                    raw[i++] = g;
                    raw[i++] = b;
                }
            }

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw);
            }

            using var png = new MemoryStream();
            png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var header = new byte[13];
            WriteBigEndian(header, 0, Width);
            WriteBigEndian(header, 4, Height);
            header[8] = 8; // bit depth
            header[9] = 2; // colour type: RGB
            WriteChunk(png, "IHDR", header);
            WriteChunk(png, "IDAT", compressed.ToArray());
            WriteChunk(png, "IEND", []);
            return png.ToArray();
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var length = new byte[4];
            WriteBigEndian(length, 0, data.Length);
            stream.Write(length);
            var typed = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type).CopyTo(typed, 0);
            data.CopyTo(typed, 4);
            stream.Write(typed);
            var crc = new byte[4];
            WriteBigEndian(crc, 0, unchecked((int)Crc32(typed)));
            stream.Write(crc);
        }

        private static void WriteBigEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static uint Crc32(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in data)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
                }
            }

            return ~crc;
        }
    }

    /// <summary>A one-page PDF with a single line of text, its cross-reference table computed.</summary>
    private static class SamplePdf
    {
        public static byte[] WithLine(string line)
        {
            var escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
            var content = $"BT /F1 18 Tf 72 720 Td ({escaped}) Tj ET";
            string[] objects =
            [
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
                $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            ];

            var pdf = new StringBuilder("%PDF-1.4\n");
            var offsets = new List<int>();
            for (var n = 0; n < objects.Length; n++)
            {
                offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
                pdf.Append($"{n + 1} 0 obj\n{objects[n]}\nendobj\n");
            }

            var xref = Encoding.ASCII.GetByteCount(pdf.ToString());
            pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
            foreach (var offset in offsets)
            {
                pdf.Append($"{offset:D10} 00000 n \n");
            }

            pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            return Encoding.ASCII.GetBytes(pdf.ToString());
        }
    }

    /// <summary>The three parts a Word document needs, holding one paragraph.</summary>
    private static class SampleDocx
    {
        public static byte[] WithParagraph(string text)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                Add(zip, "[Content_Types].xml",
                    """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
                Add(zip, "_rels/.rels",
                    """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
                Add(zip, "word/document.xml",
                    $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>{System.Security.SecurityElement.Escape(text)}</w:t></w:r></w:p></w:body></w:document>""");
            }

            return stream.ToArray();
        }

        private static void Add(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }
}
#endif
