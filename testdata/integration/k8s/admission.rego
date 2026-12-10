# Validating admission policy for Kubernetes Pod CREATE/UPDATE requests (suite 27: K8S-001..014, K8S-024, K8S-030).
# Authored in this repository. Non-Pod kinds (RBAC, Ingress, NetworkPolicy, PV/PVC, Deployment, CRD), immutable-label
# UPDATE rules and DELETE rules (K8S-015..023) are not implemented yet; those requests are admitted with an empty deny.
#
# Query data.k8s.admission.response with an AdmissionReview as input: it answers with the request uid, allowed, and,
# when denied, status.message holding every denial message sorted and joined with "; ". data.k8s.admission.deny is the
# set of denial messages. Settings come from config.json, mounted at the data root as k8s_config.
package k8s.admission

config := data.k8s_config

request := input.request

# The Pod a CREATE or UPDATE request admits; other kinds and operations are not checked.
pod := request.object if {
	request.kind.kind == "Pod"
	request.operation in {"CREATE", "UPDATE"}
}

deny contains msg if {
	some msg in pod_denials(pod)
}

deny contains msg if {
	pod
	request.namespace in config.reserved_namespaces
	msg := sprintf("namespace %q is reserved", [request.namespace])
}

response := {
	"uid": request.uid,
	"allowed": false,
	"status": {"message": concat("; ", sort(deny))},
} if {
	count(deny) > 0
} else := {"uid": request.uid, "allowed": true}

# Every denial message for one Pod object; audit.rego reuses it for the Pods replicated into data.
pod_denials(p) := ((container_denials(p) | image_denials(p)) | host_denials(p)) | metadata_denials(p)

containers(p) := array.concat(object.get(p.spec, "containers", []), object.get(p.spec, "initContainers", []))

container_denials(p) := {msg |
	some c in containers(p)
	c.securityContext.privileged == true
	msg := sprintf("container %q must not be privileged", [c.name])
} | {msg |
	some c in containers(p)
	not runs_as_non_root(p, c)
	msg := sprintf("container %q must set securityContext.runAsNonRoot to true", [c.name])
} | {msg |
	some c in containers(p)
	not has_limits(c)
	msg := sprintf("container %q must set resources.limits.cpu and resources.limits.memory", [c.name])
}

runs_as_non_root(_, c) if c.securityContext.runAsNonRoot == true

runs_as_non_root(p, c) if {
	p.spec.securityContext.runAsNonRoot == true
	not c.securityContext.runAsNonRoot == false
}

has_limits(c) if {
	c.resources.limits.cpu
	c.resources.limits.memory
}

image_denials(p) := {msg |
	some c in containers(p)
	not approved_registry(c.image)
	msg := sprintf("image %q is not from an approved registry", [c.image])
} | {msg |
	some c in containers(p)
	endswith(c.image, ":latest")
	msg := sprintf("image %q must not use the latest tag", [c.image])
} | {msg |
	some c in containers(p)
	not contains(c.image, "@sha256:")
	msg := sprintf("image %q must be pinned by digest", [c.image])
}

approved_registry(image) if {
	some registry in config.allowed_registries
	startswith(image, concat("", [registry, "/"]))
}

host_denials(p) := {msg |
	p.spec.hostNetwork == true
	msg := "pod must not use hostNetwork"
} | {msg |
	some v in object.get(p.spec, "volumes", [])
	v.hostPath
	msg := sprintf("volume %q must not use hostPath", [v.name])
}

metadata_denials(p) := {msg |
	some label in config.required_labels
	not p.metadata.labels[label]
	msg := sprintf("missing required label %q", [label])
} | {msg |
	some annotation in config.required_annotations
	not p.metadata.annotations[annotation]
	msg := sprintf("missing required annotation %q", [annotation])
} | {msg |
	object.get(p.spec, "serviceAccountName", "default") == "default"
	msg := "pod must not use the \"default\" service account"
}
