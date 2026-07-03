using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using ReactiveUI;
using AICopyrightReproducibility.Config;
using AICopyrightReproducibility.Utils;

namespace AICopyrightReproducibility.Gui.ViewModels
{
    public sealed class FieldNameRowViewModel : ViewModelBase
    {
        private string _name = "";
        public string Name { get => _name; set => this.RaiseAndSetIfChanged(ref _name, value); }
    }

    public sealed class EndpointRowViewModel : ViewModelBase
    {
        private string  _name       = "";
        private string  _url        = "";
        private string  _authType   = "";
        private string  _authKey    = "";
        private string? _authScope;
        private string  _authHeader = "Authorization";
        private string? _authScheme = "Bearer";

        public string  Name       { get => _name;       set => this.RaiseAndSetIfChanged(ref _name,       value); }
        public string  Url        { get => _url;        set => this.RaiseAndSetIfChanged(ref _url,        value); }
        public string  AuthType   { get => _authType;   set => this.RaiseAndSetIfChanged(ref _authType,   value); }
        public string  AuthKey    { get => _authKey;    set => this.RaiseAndSetIfChanged(ref _authKey,    value); }
        public string? AuthScope  { get => _authScope;  set => this.RaiseAndSetIfChanged(ref _authScope,  value); }
        public string  AuthHeader { get => _authHeader; set => this.RaiseAndSetIfChanged(ref _authHeader, value); }
        public string? AuthScheme { get => _authScheme; set => this.RaiseAndSetIfChanged(ref _authScheme, value); }

        public static readonly string[] AvailableAuthTypes   = ["api_key", "none"];
        public static readonly string[] AvailableAuthHeaders = ["Authorization", "X-API-Key", "X-Auth-Token"];
        public static readonly string[] AvailableAuthSchemes = ["Bearer", "Basic"];

        public ObservableCollection<FieldNameRowViewModel> FieldRows { get; } = new();

        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> AddFieldCommand    { get; }
        public ReactiveCommand<FieldNameRowViewModel, System.Reactive.Unit> DeleteFieldCommand { get; }

        public EndpointRowViewModel()
        {
            AddFieldCommand    = ReactiveCommand.Create(() => FieldRows.Add(new FieldNameRowViewModel()));
            DeleteFieldCommand = ReactiveCommand.Create<FieldNameRowViewModel>(r => FieldRows.Remove(r));
        }

        public static EndpointRowViewModel From(string name, EndpointConfig cfg)
        {
            var vm = new EndpointRowViewModel
            {
                Name       = name,
                Url        = cfg.Url,
                AuthType   = cfg.Auth.Type,
                AuthKey    = cfg.Auth.Key ?? "",
                AuthScope  = cfg.Auth.Scope,
                AuthHeader = cfg.Auth.Header,
                AuthScheme = cfg.Auth.Scheme,
            };
            foreach (var f in cfg.Fields)
                vm.FieldRows.Add(new FieldNameRowViewModel { Name = f });
            return vm;
        }

        public (string name, EndpointConfig cfg) ToConfig() => (Name, new EndpointConfig
        {
            Url  = Url,
            Auth = new AuthConfig
            {
                Type   = AuthType,
                Key    = string.IsNullOrWhiteSpace(AuthKey)   ? null : AuthKey,
                Scope  = string.IsNullOrWhiteSpace(AuthScope) ? null : AuthScope,
                Header = AuthHeader,
                Scheme = string.IsNullOrWhiteSpace(AuthScheme) ? null : AuthScheme,
            },
            Fields = FieldRows.Select(r => r.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList(),
        });
    }

    public sealed class EndpointsViewModel : ViewModelBase
    {
        private EndpointRowViewModel? _selectedEndpoint;
        private string?               _filePath;
        private string?               _saveError;
        private bool                  _saveSuccess;

        public ObservableCollection<EndpointRowViewModel> Endpoints { get; } = new();

        public EndpointRowViewModel? SelectedEndpoint
        {
            get => _selectedEndpoint;
            set => this.RaiseAndSetIfChanged(ref _selectedEndpoint, value);
        }

        public bool    CanEdit  => _filePath != null;
        public bool    HasItems => Endpoints.Count > 0;

        private IReadOnlyList<string> _availableSecretNames = Array.Empty<string>();
        public IReadOnlyList<string> AvailableSecretNames
        {
            get => _availableSecretNames;
            internal set { _availableSecretNames = value; this.RaisePropertyChanged(); }
        }

        public string? SaveError
        {
            get => _saveError;
            private set => this.RaiseAndSetIfChanged(ref _saveError, value);
        }

        public bool SaveSuccess
        {
            get => _saveSuccess;
            private set => this.RaiseAndSetIfChanged(ref _saveSuccess, value);
        }

        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> SaveCommand   { get; }
        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> AddCommand    { get; }
        public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> DeleteCommand { get; }

        public EndpointsViewModel()
        {
            Endpoints.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(HasItems));

            SaveCommand   = ReactiveCommand.Create(ExecuteSave);
            AddCommand    = ReactiveCommand.Create(ExecuteAdd);
            DeleteCommand = ReactiveCommand.Create(ExecuteDelete,
                this.WhenAnyValue(x => x.SelectedEndpoint).Select(e => e != null));
        }

        public void LoadFrom(EndpointsConfig cfg, string? filePath)
        {
            Endpoints.Clear();
            foreach (var (name, ep) in cfg.Endpoints)
                Endpoints.Add(EndpointRowViewModel.From(name, ep));
            SelectedEndpoint = Endpoints.FirstOrDefault();
            _filePath   = filePath;
            this.RaisePropertyChanged(nameof(CanEdit));
            SaveError   = null;
            SaveSuccess = false;
        }

        private void ExecuteSave()
        {
            if (_filePath == null) return;
            try
            {
                var dict    = Endpoints.Where(e => !string.IsNullOrWhiteSpace(e.Name))
                                       .ToDictionary(e => e.Name, e => e.ToConfig().cfg);
                var wrapper = new { endpoints = dict };
                var opts    = new JsonSerializerOptions(ProjectLoader.ReadOpts) { WriteIndented = true };
                File.WriteAllText(_filePath, JsonSerializer.Serialize(wrapper, opts));
                SaveError   = null;
                SaveSuccess = true;
                _ = Task.Delay(2500).ContinueWith(_ =>
                    Dispatcher.UIThread.Post(() => SaveSuccess = false));
            }
            catch (Exception ex)
            {
                SaveError = $"Save failed: {ex.Message}";
            }
        }

        private void ExecuteAdd()
        {
            var e = new EndpointRowViewModel { Name = "new_endpoint" };
            Endpoints.Add(e);
            SelectedEndpoint = e;
        }

        private void ExecuteDelete()
        {
            if (SelectedEndpoint == null) return;
            int idx = Endpoints.IndexOf(SelectedEndpoint);
            Endpoints.Remove(SelectedEndpoint);
            SelectedEndpoint = Endpoints.Count > 0 ? Endpoints[Math.Max(0, idx - 1)] : null;
        }
    }
}
