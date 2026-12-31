using System;
using System.Linq;

namespace CodegenExplorer.Editor
{
    internal sealed class MethodInspection
    {
        private readonly MethodPanes panes;
        private readonly EditorLookup lookup;
        private readonly string project;
        private CodegenTarget target;
        private Il2CppMethodReader cppReader;
        private NativeCopy[] locations = Array.Empty<NativeCopy>();

        public SourceMethod[] Bodies { get; private set; } = Array.Empty<SourceMethod>();
        public NativeCopy SelectedLocation { get; private set; }
        public int LocationCount => locations.Length;
        public bool ShowLocationPicker => LocationCount > 1 ||
            (LocationCount == 1 && panes.Native.Method == null && !lookup.IsRunning);
        public string CppStatus { get; private set; }
        public string NativeStatus { get; private set; }
        public string NativeBuildInfo { get; private set; }

        public MethodInspection(MethodPanes panes, string project, Action repaint)
        {
            this.panes = panes;
            this.project = project;
            lookup = new EditorLookup(repaint);
        }

        public void Cancel() => lookup.Cancel();

        public void RefreshBuildStatus()
        {
            if (panes.Source.Method == null)
                CppStatus = target.LocateBuild(project).MissingOutputMessage(target.Label);
        }

        public void Load(SourceFile file, CodegenTarget selectedTarget)
        {
            target = selectedTarget;
            Bodies = Array.Empty<SourceMethod>();
            cppReader = null;
            ResetBody(null);
            var method = panes.Source.Method;
            if (method == null)
            {
                RefreshBuildStatus();
                return;
            }

            CppStatus = "Looking up generated C++…";
            cppReader = new Il2CppMethodReader(file, project, method, target);
            lookup.Run(cppReader.Read, results =>
            {
                Bodies = results;
                SelectBody(results[0], true);
            }, message => CppStatus = message);
        }

        private void ResetBody(SourceMethod body)
        {
            lookup.Cancel();
            panes.SetCpp(body);
            panes.SetNative(null);
            SelectedLocation = null;
            locations = Array.Empty<NativeCopy>();
            NativeBuildInfo = null;
            NativeStatus = null;
        }

        public void SelectBody(SourceMethod body, bool initial = false)
        {
            if (body == panes.Cpp.Method)
                return;

            ResetBody(body);
            NativeStatus = $"Reading {target.Architecture} symbols…";
            var related = Il2CppMethodReader.RelatedBodies(Bodies, body);
            var reader = target.CreateNativeReader(cppReader.Build, related, cppReader);
            lookup.Run(reader.Discover, copies =>
            {
                locations = copies;
                Bodies = Bodies.Union(copies.Select(copy => copy.Cpp)).ToArray();
                NativeBuildInfo = reader.BuildInfo;
                var first = copies.FirstOrDefault(copy => copy.Cpp == body);
                if (first != null || initial)
                    SelectLocation(first ?? copies[0]);
                else
                    NativeStatus = $"No native code for this C++ body. Choose another location in the {target.Architecture} header.";
            }, message => NativeStatus = message);
        }

        public CodeLocation[] LocationRows() => CodeLocation.Create(locations, panes.Source.Method, cppReader);

        public void SelectLocation(NativeCopy copy)
        {
            if (!locations.Contains(copy) || (copy == SelectedLocation && panes.Native.Method != null))
                return;

            if (copy.Cpp != panes.Cpp.Method)
                panes.SetCpp(copy.Cpp);
            SelectedLocation = copy;
            panes.SetNative(null);
            NativeStatus = $"Reading selected {target.Architecture} location…";
            lookup.Run(copy.Read, panes.SetNative, message => NativeStatus = message);
        }
    }
}
